using BD.WTTS.Client.Services.Agent;
using BD.WTTS.Client.Tools.AgentCli;
using BD.WTTS.Models;
using BD.WTTS.Settings;
using EProxyMode = BD.WTTS.Enums.ProxyMode;

namespace BD.WTTS.Services;

/// <summary>
/// 将本机控制端点（Agent CLI）的命令转发到 Accelerator 插件的 ProxyService。
/// </summary>
public static class AgentCommandHandler
{
    static readonly object sync = new();

    /// <summary>
    /// 注册命令处理器（幂等）。
    /// </summary>
    public static void Register()
    {
        lock (sync)
        {
            AgentControlServer.CommandHandler = HandleAsync;
        }
    }

    static async Task<AgentCommandResponse> HandleAsync(AgentCommandRequest req)
    {
        var command = req.Command?.Trim().ToLowerInvariant() ?? string.Empty;
        try
        {
            switch (command)
            {
                case AgentProtocol.CmdStart:
                    return await StartAsync();
                case AgentProtocol.CmdStop:
                    return await StopAsync();
                case AgentProtocol.CmdToggle:
                    return await ToggleAsync();
                case AgentProtocol.CmdGithubOn:
                    return await SetGithubAsync(true);
                case AgentProtocol.CmdGithubOff:
                    return await SetGithubAsync(false);
                case AgentProtocol.CmdMode:
                    return await SetModeAsync(req.Value);
                case AgentProtocol.CmdList:
                    return await BuildResponseAsync("已列出加速项目", true);
                case AgentProtocol.CmdQuit:
                    return await QuitAsync();
                default:
                    return await FailAsync($"未知命令: {req.Command}");
            }
        }
        catch (Exception ex)
        {
            Log.Error(nameof(AgentCommandHandler), ex, "Agent command failed: {command}", command);
            return await FailAsync(ex.Message);
        }
    }

    static async Task<AgentCommandResponse> StartAsync()
    {
        var result = await MainThread2.InvokeOnMainThreadAsync(async () =>
        {
            var props = ProxyService.Current;
            if (props.ProxyStatus)
                return (Already: true, Running: true);
            await props.StartOrStopProxyService(true);
            return (Already: false, Running: props.ProxyStatus);
        });
        return await BuildResponseAsync(result.Already ? "代理已在运行" : "代理已启动", result.Running);
    }

    static async Task<AgentCommandResponse> StopAsync()
    {
        var result = await MainThread2.InvokeOnMainThreadAsync(async () =>
        {
            var props = ProxyService.Current;
            if (!props.ProxyStatus)
                return (Already: true, Running: false);
            await props.StartOrStopProxyService(false);
            return (Already: false, Running: props.ProxyStatus);
        });
        return await BuildResponseAsync(result.Already ? "代理未运行" : "代理已停止", !result.Running);
    }

    static async Task<AgentCommandResponse> ToggleAsync()
    {
        var result = await MainThread2.InvokeOnMainThreadAsync(async () =>
        {
            var props = ProxyService.Current;
            var target = !props.ProxyStatus;
            await props.StartOrStopProxyService(target);
            return (Target: target, Ok: props.ProxyStatus == target, Running: props.ProxyStatus);
        });
        return await BuildResponseAsync(result.Running ? "代理已启动" : "代理已停止", result.Ok);
    }

    static async Task<AgentCommandResponse> SetGithubAsync(bool enable)
    {
        var ok = await MainThread2.InvokeOnMainThreadAsync(async () =>
        {
            var props = ProxyService.Current;
            var group = props.ProxyDomains.Items.FirstOrDefault(x =>
                string.Equals(x.Name, BuiltInAccelerateProjects.GitHubGroupName, StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                var builtIn = BuiltInAccelerateProjects.CreateGitHubGroup();
                builtIn.ThreeStateEnable = enable;
                props.ProxyDomains.AddOrUpdate(builtIn);
            }
            else
            {
                group.ThreeStateEnable = enable;
            }
            ProxySettings.SupportProxyServicesStatus.RaiseValueChanged();
            if (props.ProxyStatus)
            {
                // 运行中修改项目后重启代理使配置生效，失败时保留原状态。
                await props.StartOrStopProxyService(false);
                if (enable)
                    await props.StartOrStopProxyService(true);
            }
            return props.ProxyDomains.Items.Any(x =>
                string.Equals(x.Name, BuiltInAccelerateProjects.GitHubGroupName, StringComparison.OrdinalIgnoreCase) &&
                x.ThreeStateEnable == enable);
        });
        return await BuildResponseAsync(enable ? "已启用 GitHub 加速" : "已禁用 GitHub 加速", ok);
    }

    static async Task<AgentCommandResponse> SetModeAsync(string? value)
    {
        var modeText = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (modeText is not ("hosts" or "system" or "pac"))
            return await FailAsync("不支持的代理模式，可选: hosts, system, pac");
        var mode = modeText switch
        {
            "hosts" => EProxyMode.Hosts,
            "system" => EProxyMode.System,
            _ => EProxyMode.PAC,
        };
        var applied = await MainThread2.InvokeOnMainThreadAsync(() =>
        {
            if (!ProxySettings.ProxyModes.Contains(mode))
                return false;
            ProxySettings.ProxyMode.Value = mode;
            ProxySettings.ProxyMode.Save();
            return true;
        });
        if (!applied)
            return await FailAsync($"当前平台不支持代理模式: {mode}");
        return await BuildResponseAsync($"代理模式已设置为 {mode}", true);
    }

    static async Task<AgentCommandResponse> QuitAsync()
    {
        var state = await CaptureStateAsync();
        if (state != null)
            SafeWrite(state);
        _ = Task.Run(async () =>
        {
            await Task.Delay(300).ConfigureAwait(false);
            try
            {
                await MainThread2.InvokeOnMainThreadAsync(static () => IApplication.Instance.Shutdown());
            }
            catch (Exception ex)
            {
                Log.Warn(nameof(AgentCommandHandler), ex, "Shutdown main process failed.");
            }
        });
        return new AgentCommandResponse { Ok = true, Message = "正在退出主进程", State = state };
    }

    static async Task<AgentCommandResponse> FailAsync(string error)
    {
        var state = await CaptureStateAsync();
        if (state != null)
            SafeWrite(state);
        return new AgentCommandResponse { Ok = false, Error = error, State = state };
    }

    static async Task<AgentCommandResponse> BuildResponseAsync(string message, bool ok)
    {
        var state = await CaptureStateAsync();
        if (state != null)
            SafeWrite(state);
        return new AgentCommandResponse { Ok = ok, Message = message, State = state };
    }

    static async Task<AgentState?> CaptureStateAsync()
    {
        try
        {
            return await MainThread2.InvokeOnMainThreadAsync(CaptureState);
        }
        catch (Exception ex)
        {
            Log.Warn(nameof(AgentCommandHandler), ex, "Capture agent state failed.");
            return null;
        }
    }

    static AgentState CaptureState()
    {
        var props = ProxyService.Current;
        var projects = new List<AgentProject>();
        AccelerateProjectGroupDTO? github = null;
        if (props.ProxyDomains.Items != null)
        {
            foreach (var g in props.ProxyDomains.Items)
            {
                if (g.Items != null)
                {
                    foreach (var item in g.Items)
                    {
                        projects.Add(new AgentProject
                        {
                            Name = item.Name,
                            Group = g.Name,
                            Enabled = item.ThreeStateEnable == true,
                            Domains = item.MatchDomainNames,
                        });
                    }
                }
                if (string.Equals(g.Name, BuiltInAccelerateProjects.GitHubGroupName, StringComparison.OrdinalIgnoreCase))
                    github = g;
            }
        }
        return new AgentState
        {
            Version = AssemblyInfo.Version,
            Running = props.ProxyStatus,
            Pid = Environment.ProcessId,
            ProxyMode = ProxySettings.ProxyModeValue.ToString(),
            GithubEnabled = github?.ThreeStateEnable == true,
            Projects = projects,
        };
    }

    static void SafeWrite(AgentState state)
    {
        try { AgentStateStore.Write(state); }
        catch (Exception ex) { Log.Warn(nameof(AgentCommandHandler), ex, "Write agent state failed."); }
    }
}
