using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BD.WTTS.Client.Services.Agent;
using BD.WTTS.Client.Tools.AgentCli;
using BD.WTTS.Models;

namespace BD.WTTS.UnitTest;

[NonParallelizable]
public sealed class AgentToolkitTest
{
    string? previousStateDir;

    [SetUp]
    public void SetUp()
    {
        previousStateDir = Environment.GetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR");
        Environment.SetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR",
            Path.Combine(Path.GetTempPath(), "watt-test-" + Guid.NewGuid().ToString("N")));
    }

    [TearDown]
    public void TearDown()
    {
        var dir = Environment.GetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR");
        Environment.SetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR", previousStateDir);
        if (!string.IsNullOrEmpty(dir))
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Test]
    public void BuiltInGitHubGroup_IsCompleteAndContainsRequiredDomains()
    {
        var group = BuiltInAccelerateProjects.CreateGitHubGroup();
        Assert.Multiple(() =>
        {
            Assert.That(BuiltInAccelerateProjects.GitHubGroupName, Is.EqualTo("GitHub"));
            Assert.That(group.Name, Is.EqualTo(BuiltInAccelerateProjects.GitHubGroupName));
            Assert.That(group.Items, Is.Not.Null.And.Not.Empty);
            Assert.That(group.ThreeStateEnable, Is.True);
        });

        var items = group.Items!;
        foreach (var item in items)
        {
            Assert.Multiple(() =>
            {
                Assert.That(item.ThreeStateEnable, Is.True, item.Name);
                Assert.That(item.Id, Is.Not.EqualTo(Guid.Empty), item.Name);
                Assert.That(item.MatchDomainNames, Is.Not.Null.And.Not.Empty, item.Name);
            });
        }

        var domains = items.SelectMany(x => x.DomainNamesArray).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] required =
        [
            "github.com",
            "api.github.com",
            "raw.githubusercontent.com",
            "objects.githubusercontent.com",
            "codeload.github.com",
            "github.githubassets.com",
            "avatars.githubusercontent.com",
            "gist.github.com",
        ];
        Assert.That(domains, Is.SupersetOf(required));
    }

    [Test]
    public void AgentStateStore_WriteAndRead_RoundTrips()
    {
        var dir = Environment.GetEnvironmentVariable("WATT_TOOLKIT_STATE_DIR")!;
        Assert.That(AgentStateStore.StateFilePath, Is.EqualTo(Path.Combine(dir, "agent-state.json")));
        Assert.That(AgentStateStore.Read(), Is.Null);

        var state = new AgentState
        {
            Version = "1.2.3",
            Running = true,
            Port = 45678,
            GithubEnabled = true,
            ProxyMode = "Hosts",
            Pid = Environment.ProcessId,
            Projects =
            [
                new AgentProject { Name = "GitHub", Group = "GitHub", Enabled = true, Domains = "github.com;api.github.com" },
            ],
        };
        AgentStateStore.Write(state);
        var read = AgentStateStore.Read();
        Assert.That(read, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(read!.Running, Is.True);
            Assert.That(read.Port, Is.EqualTo(45678));
            Assert.That(read.GithubEnabled, Is.True);
            Assert.That(read.ProxyMode, Is.EqualTo("Hosts"));
            Assert.That(read.Pid, Is.EqualTo(Environment.ProcessId));
            Assert.That(read.Projects, Has.Count.EqualTo(1));
            Assert.That(read.Projects![0].Name, Is.EqualTo("GitHub"));
            Assert.That(read.Projects[0].Group, Is.EqualTo("GitHub"));
            Assert.That(read.Projects[0].Enabled, Is.True);
            Assert.That(read.Projects[0].Domains, Is.EqualTo("github.com;api.github.com"));
        });
    }

    [Test]
    public async Task ExecuteAsync_ValidatesCommands()
    {
        foreach (var cmd in new[] { "", "unknown" })
        {
            var resp = await AgentControlServer.ExecuteAsync(
                new AgentCommandRequest { Command = cmd },
                _ => Task.FromResult(new AgentCommandResponse { Ok = true, Message = "ok" }));
            Assert.That(resp.Ok, Is.False, $"command '{cmd}'");
            Assert.That(string.IsNullOrWhiteSpace(resp.Error), Is.False, $"command '{cmd}'");
        }

        var ok = await AgentControlServer.ExecuteAsync(
            new AgentCommandRequest { Command = AgentProtocol.CmdStart },
            _ => Task.FromResult(new AgentCommandResponse { Ok = true, Message = "ok" }));
        Assert.That(ok.Ok, Is.True);
        Assert.That(ok.Message, Is.EqualTo("ok"));

        var failed = await AgentControlServer.ExecuteAsync(
            new AgentCommandRequest { Command = AgentProtocol.CmdStart },
            _ => throw new InvalidOperationException("boom"));
        Assert.That(failed.Ok, Is.False);
        Assert.That(failed.Error, Does.Contain("boom"));
    }

    [Test]
    public async Task AgentCli_StatusWithoutState_ReturnsNotRunning()
    {
        var outW = new StringWriter();
        var errW = new StringWriter();
        var code = await AgentCliEntry.RunAsync(["status"], outW, errW);
        Assert.That(code, Is.EqualTo(AgentCliEntry.ExitNotRunning));
        Assert.That(outW.ToString(), Does.Contain("\"running\": false"));

        outW = new StringWriter();
        errW = new StringWriter();
        var unknownCode = await AgentCliEntry.RunAsync(["no-such-cmd"], outW, errW);
        Assert.That(unknownCode, Is.EqualTo(AgentCliEntry.ExitError));
    }

    [Test]
    public async Task AgentCli_Start_SendsCommandToControlServer()
    {
        var port = GetFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var body = "{\"ok\":true,\"message\":\"ok\",\"state\":{\"version\":\"1\",\"running\":true,\"port\":" + port + ",\"pid\":" + Environment.ProcessId + "}}";
            var bytes = Encoding.UTF8.GetBytes(body);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        AgentStateStore.Write(new AgentState
        {
            Version = "1",
            Pid = Environment.ProcessId,
            Port = port,
            Running = true,
        });

        try
        {
            var outW = new StringWriter();
            var errW = new StringWriter();
            var code = await AgentCliEntry.RunAsync(["start"], outW, errW);
            await serverTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(code, Is.EqualTo(AgentCliEntry.ExitOk), errW.ToString());
            Assert.That(outW.ToString(), Does.Contain("\"ok\": true"));
        }
        finally
        {
            try { listener.Stop(); } catch { }
        }
    }

    static int GetFreePort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }
}
