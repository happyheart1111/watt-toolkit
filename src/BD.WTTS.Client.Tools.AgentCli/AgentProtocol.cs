using System.Text.Json.Serialization;

namespace BD.WTTS.Client.Tools.AgentCli;

/// <summary>
/// 本地 HTTP 控制端点约定（仅监听 127.0.0.1）。
/// POST /command  body {"command":"...","value":"..."} -> {"ok":bool,"message":...,"error":...,"state":{...}}
/// GET  /status                             -> {"state":{...}}
/// </summary>
public static class AgentProtocol
{
    public const string CommandPath = "/command";
    public const string StatusPath = "/status";

    public const string CmdStart = "start";
    public const string CmdStop = "stop";
    public const string CmdToggle = "toggle";
    public const string CmdGithubOn = "github-on";
    public const string CmdGithubOff = "github-off";
    public const string CmdMode = "mode";
    public const string CmdList = "list";
    public const string CmdQuit = "quit";
}

public sealed class AgentCommandRequest
{
    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public string? Value { get; set; }
}

public sealed class AgentCommandResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("state")]
    public AgentState? State { get; set; }
}

public sealed class AgentStatusResponse
{
    [JsonPropertyName("state")]
    public AgentState? State { get; set; }
}
