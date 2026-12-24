using System.Net.Http;
using System.Text;
using System.Text.Json;
using BD.WTTS.Client.Tools.AgentCli;

namespace BD.WTTS.Client.Tools.AgentCli;

public static class Program
{
    public static int Main(string[] args)
    {
        return AgentCliEntry.Run(args, Console.Out, Console.Error);
    }
}

public static class AgentCliEntry
{
    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitNotRunning = 3;

    static readonly JsonSerializerOptions OutJson = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    static void Out(TextWriter w, object obj) => w.WriteLine(JsonSerializer.Serialize(obj, OutJson));

    public static int Run(string[] args, TextWriter outW, TextWriter errW)
    {
        return RunAsync(args, outW, errW).GetAwaiter().GetResult();
    }

    public static async Task<int> RunAsync(string[] args, TextWriter outW, TextWriter errW)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            outW.WriteLine(Usage);
            return ExitOk;
        }

        var cmd = args[0];
        switch (cmd)
        {
            case "status":
                return DoStatus(outW);
            case "start":
                return await SendAsync(new AgentCommandRequest { Command = AgentProtocol.CmdStart }, outW, errW).ConfigureAwait(false);
            case "stop":
                return await SendAsync(new AgentCommandRequest { Command = AgentProtocol.CmdStop }, outW, errW).ConfigureAwait(false);
            case "toggle":
                return await SendAsync(new AgentCommandRequest { Command = AgentProtocol.CmdToggle }, outW, errW).ConfigureAwait(false);
            case "github":
                if (args.Length < 2 || args[1] is not ("on" or "off"))
                {
                    errW.WriteLine("用法: watt-toolkit github on|off");
                    return ExitError;
                }
                return await SendAsync(new AgentCommandRequest
                {
                    Command = args[1] == "on" ? AgentProtocol.CmdGithubOn : AgentProtocol.CmdGithubOff,
                }, outW, errW).ConfigureAwait(false);
            case "mode":
                if (args.Length < 2 || args[1] is not ("hosts" or "system" or "pac"))
                {
                    errW.WriteLine("用法: watt-toolkit mode hosts|system|pac");
                    return ExitError;
                }
                return await SendAsync(new AgentCommandRequest
                {
                    Command = AgentProtocol.CmdMode,
                    Value = args[1],
                }, outW, errW).ConfigureAwait(false);
            case "list":
                return await SendAsync(new AgentCommandRequest { Command = AgentProtocol.CmdList }, outW, errW).ConfigureAwait(false);
            case "quit":
                return await SendAsync(new AgentCommandRequest { Command = AgentProtocol.CmdQuit }, outW, errW).ConfigureAwait(false);
            default:
                errW.WriteLine($"未知命令: {cmd}");
                errW.WriteLine(Usage);
                return ExitError;
        }
    }

    static int DoStatus(TextWriter outW)
    {
        var state = AgentStateStore.Read();
        if (state is null)
        {
            Out(outW, new AgentState { Running = false, Version = GetVersion() });
            return ExitNotRunning;
        }
        var alive = state.Running && AgentStateStore.IsProcessAlive(state.Pid);
        state.Running = alive;
        Out(outW, state);
        return alive ? ExitOk : ExitNotRunning;
    }

    static string GetVersion()
    {
        try
        {
            return typeof(AgentCliEntry).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        }
        catch
        {
            return "0.0.0";
        }
    }

    static async Task<int> SendAsync(AgentCommandRequest req, TextWriter outW, TextWriter errW)
    {
        var state = AgentStateStore.Read();
        if (state is null || state.Port <= 0 || !AgentStateStore.IsProcessAlive(state.Pid))
        {
            errW.WriteLine("WattToolkit 代理主进程未运行（控制端点不可达）。请先启动桌面程序或 daemon。");
            return ExitNotRunning;
        }

        var url = $"http://127.0.0.1:{state.Port}{AgentProtocol.CommandPath}";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var body = JsonSerializer.Serialize(req);
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var resp = await http.PostAsync(url, content).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                errW.WriteLine($"控制端点返回空响应 (HTTP {(int)resp.StatusCode})");
                return ExitError;
            }
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                var ok = root.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                if (ok)
                {
                    // 若响应带回最新状态，刷新本地状态文件（主进程本身也会写）。
                    if (root.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.Object)
                    {
                        try
                        {
                            var newState = JsonSerializer.Deserialize<AgentState>(st.GetRawText(), AgentStateStore.SerializerOptions);
                            if (newState is not null)
                                AgentStateStore.Write(newState);
                        }
                        catch { }
                    }
                    outW.WriteLine(JsonSerializer.Serialize(root, OutJson));
                    return ExitOk;
                }
                var err = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String
                    ? e.GetString()
                    : "操作失败";
                errW.WriteLine(err);
                outW.WriteLine(JsonSerializer.Serialize(root, OutJson));
                return ExitError;
            }
            catch (JsonException)
            {
                errW.WriteLine($"控制端点返回非法 JSON: {text}");
                return ExitError;
            }
        }
        catch (TaskCanceledException)
        {
            errW.WriteLine("等待控制端点响应超时。");
            return ExitError;
        }
        catch (Exception ex)
        {
            errW.WriteLine($"无法连接控制端点 127.0.0.1:{state.Port}: {ex.Message}");
            return ExitNotRunning;
        }
    }

    public const string Usage =
        """
        watt-toolkit - Watt Toolkit Agent CLI

        用法:
          watt-toolkit status              读取状态文件（不要求主进程在运行）
          watt-toolkit start               启动代理
          watt-toolkit stop                停止代理
          watt-toolkit toggle              切换代理启停
          watt-toolkit github on|off       开关 GitHub 加速
          watt-toolkit mode hosts|system|pac  切换代理模式
          watt-toolkit list                列出加速项目与启用状态
          watt-toolkit quit                退出主进程
        """;
}
