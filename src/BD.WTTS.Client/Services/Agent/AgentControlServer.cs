using System.Net;
using BD.WTTS.Client.Tools.AgentCli;
using JsonException = System.Text.Json.JsonException;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace BD.WTTS.Client.Services.Agent;

/// <summary>
/// 主进程本机控制端点（仅监听 127.0.0.1），供 Agent CLI 查询状态与下发加速命令。
/// </summary>
public static class AgentControlServer
{
    const int MaxBodyBytes = 64 * 1024;

    static HttpListener? listener;
    static CancellationTokenSource? cts;
    static int port;

    /// <summary>
    /// 加速插件提供的命令处理器；未注册时相关命令返回明确错误。
    /// </summary>
    public static Func<AgentCommandRequest, Task<AgentCommandResponse>>? CommandHandler { get; set; }

    public static bool IsRunning => listener?.IsListening == true;

    public static int Port => port;

    public static void Start()
    {
        if (IsRunning)
            return;
        try
        {
            port = GetFreePort();
            listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            _ = Task.Run(() => LoopAsync(listener, token), CancellationToken.None);
            var state = CreateBaseState();
            AgentStateStore.Write(state);
        }
        catch (Exception ex)
        {
            Log.Error(nameof(AgentControlServer), ex, "Failed to start agent control endpoint.");
            try { listener?.Close(); } catch { }
            listener = null;
            port = 0;
        }
    }

    public static void Stop()
    {
        try
        {
            cts?.Cancel();
            if (listener != null)
            {
                if (listener.IsListening)
                    listener.Stop();
                listener.Close();
            }
            listener = null;
            var state = AgentStateStore.Read();
            if (state != null)
            {
                state.Running = false;
                state.Port = 0;
                if (state.Pid == Environment.ProcessId)
                    state.Pid = 0;
                AgentStateStore.Write(state);
            }
        }
        catch (Exception ex)
        {
            Log.Error(nameof(AgentControlServer), ex, "Failed to stop agent control endpoint.");
        }
        finally
        {
            cts?.Dispose();
            cts = null;
            port = 0;
        }
    }

    static int GetFreePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    static async Task LoopAsync(HttpListener l, CancellationToken token)
    {
        while (!token.IsCancellationRequested && l.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await l.GetContextAsync().WaitAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error(nameof(AgentControlServer), ex, "Accept agent request failed.");
                continue;
            }
            _ = Task.Run(() => HandleRequestAsync(ctx), CancellationToken.None);
        }
    }

    static async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        try
        {
            var req = ctx.Request;
            var path = req.Url?.AbsolutePath?.TrimEnd('/') ?? string.Empty;
            if (req.HttpMethod == "GET" && path == AgentProtocol.StatusPath)
            {
                var state = AgentStateStore.Read() ?? CreateBaseState();
                Normalize(state);
                await WriteJsonAsync(ctx, 200, new AgentStatusResponse { State = state });
                return;
            }
            if (req.HttpMethod == "POST" && path == AgentProtocol.CommandPath)
            {
                AgentCommandRequest? cmd = null;
                try
                {
                    using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
                    var body = await reader.ReadToEndAsync();
                    if (body.Length > MaxBodyBytes)
                    {
                        await WriteCommandErrorAsync(ctx, "请求体过大");
                        return;
                    }
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        cmd = JsonSerializer.Deserialize<AgentCommandRequest>(body, AgentStateStore.SerializerOptions);
                    }
                }
                catch (JsonException)
                {
                    await WriteCommandErrorAsync(ctx, "命令 JSON 格式错误");
                    return;
                }
                if (cmd == null)
                {
                    await WriteCommandErrorAsync(ctx, "命令不能为空");
                    return;
                }
                var resp = await ExecuteAsync(cmd, CommandHandler);
                await WriteJsonAsync(ctx, 200, resp);
                return;
            }
            await WriteJsonAsync(ctx, 404, new AgentCommandResponse { Ok = false, Error = "未知路径或方法" });
        }
        catch (Exception ex)
        {
            Log.Error(nameof(AgentControlServer), ex, "Handle agent request failed.");
            try
            {
                await WriteJsonAsync(ctx, 500, new AgentCommandResponse
                {
                    Ok = false,
                    Error = ex.Message,
                    State = RefreshState(),
                });
            }
            catch { }
        }
    }

    static async Task WriteCommandErrorAsync(HttpListenerContext ctx, string error)
    {
        await WriteJsonAsync(ctx, 200, new AgentCommandResponse
        {
            Ok = false,
            Error = error,
            State = RefreshState(),
        });
    }

    static async Task WriteJsonAsync(HttpListenerContext ctx, int statusCode, object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType(), AgentStateStore.SerializerOptions);
        var resp = ctx.Response;
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        resp.Headers["Connection"] = "close";
        await resp.OutputStream.WriteAsync(bytes);
        await resp.OutputStream.FlushAsync();
        resp.Close();
    }

    /// <summary>
    /// 纯命令分发入口，便于单元测试。
    /// </summary>
    public static async Task<AgentCommandResponse> ExecuteAsync(
        AgentCommandRequest req,
        Func<AgentCommandRequest, Task<AgentCommandResponse>>? handler = null)
    {
        handler ??= CommandHandler;
        var command = req.Command?.Trim().ToLowerInvariant() ?? string.Empty;
        if (command.Length == 0)
        {
            return Refresh(new AgentCommandResponse { Ok = false, Error = "命令不能为空" });
        }
        if (command is not (AgentProtocol.CmdStart or AgentProtocol.CmdStop or AgentProtocol.CmdToggle
            or AgentProtocol.CmdGithubOn or AgentProtocol.CmdGithubOff or AgentProtocol.CmdMode or AgentProtocol.CmdList
            or AgentProtocol.CmdQuit))
        {
            return Refresh(new AgentCommandResponse { Ok = false, Error = $"未知命令: {req.Command}" });
        }
        if (handler == null)
        {
            return Refresh(new AgentCommandResponse { Ok = false, Error = "加速插件尚未初始化，命令暂不可用" });
        }
        try
        {
            var resp = await handler(req);
            resp ??= new AgentCommandResponse { Ok = false, Error = "命令处理无响应" };
            return Refresh(resp);
        }
        catch (Exception ex)
        {
            return Refresh(new AgentCommandResponse { Ok = false, Error = ex.Message });
        }
    }

    static AgentCommandResponse Refresh(AgentCommandResponse resp)
    {
        if (resp.State != null)
        {
            // 保留处理器返回的最新状态（其中含插件内存中的运行/项目状态），补齐端口与进程信息后落盘。
            Normalize(resp.State);
            try { AgentStateStore.Write(resp.State); } catch { }
            return resp;
        }
        resp.State = RefreshState();
        return resp;
    }

    static AgentState RefreshState()
    {
        var state = AgentStateStore.Read() ?? CreateBaseState();
        Normalize(state);
        try { AgentStateStore.Write(state); } catch { }
        return state;
    }

    static AgentState CreateBaseState() => new()
    {
        Version = AssemblyInfo.Version,
        Port = port,
        Pid = Environment.ProcessId,
        Running = false,
        GithubEnabled = false,
        ProxyMode = "Hosts",
    };

    static void Normalize(AgentState state)
    {
        if (string.IsNullOrWhiteSpace(state.Version))
            state.Version = AssemblyInfo.Version;
        if (port > 0)
            state.Port = port;
        if (state.Pid <= 0)
            state.Pid = Environment.ProcessId;
    }
}
