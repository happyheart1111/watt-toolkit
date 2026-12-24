using System.Text.Json;
using System.Text.Json.Serialization;

namespace BD.WTTS.Client.Tools.AgentCli;

/// <summary>
/// 持久化到磁盘的代理主进程状态快照，供 Agent CLI 在无主进程运行时读取。
/// </summary>
public sealed class AgentState
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("running")]
    public bool Running { get; set; }

    [JsonPropertyName("port")]
    public int Port { get; set; }

    [JsonPropertyName("githubEnabled")]
    public bool GithubEnabled { get; set; }

    [JsonPropertyName("proxyMode")]
    public string ProxyMode { get; set; } = string.Empty;

    [JsonPropertyName("pid")]
    public int Pid { get; set; }

    [JsonPropertyName("projects")]
    public List<AgentProject>? Projects { get; set; }
}

public sealed class AgentProject
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("group")]
    public string Group { get; set; } = string.Empty;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("domains")]
    public string Domains { get; set; } = string.Empty;
}

public static class AgentStateStore
{
    public const string StateFileName = "agent-state.json";

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static JsonSerializerOptions SerializerOptions => JsonOptions;

    public static string StateDirectory
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR");
            if (!string.IsNullOrWhiteSpace(env))
                return env;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home))
                home = Environment.GetEnvironmentVariable("HOME") ?? ".";
            return Path.Combine(home, ".local", "share", "WattToolkit");
        }
    }

    public static string StateFilePath => Path.Combine(StateDirectory, StateFileName);

    public static AgentState? Read()
    {
        try
        {
            var path = StateFilePath;
            if (!File.Exists(path))
                return null;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<AgentState>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 先写临时文件再重命名覆盖，避免读到半截内容。
    /// </summary>
    public static void Write(AgentState state)
    {
        var dir = StateDirectory;
        Directory.CreateDirectory(dir);
        var path = StateFilePath;
        var tmp = path + "." + Environment.ProcessId + ".tmp";
        var json = JsonSerializer.Serialize(state, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    public static bool IsProcessAlive(int pid)
    {
        if (pid <= 0)
            return false;
        try
        {
            var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }
}
