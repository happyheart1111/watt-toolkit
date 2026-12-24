using BD.WTTS.Enums;

namespace BD.WTTS.Models;

/// <summary>
/// 内置加速项目数据，在服务端数据不可用（离线 / 请求失败）时作为回退数据使用。
/// </summary>
public static class BuiltInAccelerateProjects
{
    /// <summary>
    /// 内置 GitHub 加速项目组名称，同时作为 ProxyDomains 的键。
    /// </summary>
    public const string GitHubGroupName = "GitHub";

    const string version = "1";

    static AccelerateProjectDTO Create(
        string name,
        string matchDomainNames,
        int order,
        string id)
    {
        return new AccelerateProjectDTO
        {
            Name = name,
            ProxyType = ProxyType.Local,
            MatchDomainNames = matchDomainNames,
            ListenDomainNames = matchDomainNames,
            ForwardDomainNames = string.Empty,
            IgnoreSSLCertVerification = false,
            FakeServerName = null,
            FakeUserAgent = null,
            Port = 0,
            Id = new Guid(id),
            Order = order,
            Version = version,
            Checked = true,
            ThreeStateEnable = true,
        };
    }

    /// <summary>
    /// 内置 GitHub 加速项目集合。
    /// </summary>
    public static IReadOnlyList<AccelerateProjectDTO> CreateGitHubProjects()
    {
        return new[]
        {
            Create("GitHub",
                "github.com;github.io;github.dev;github.blog;githubstatus.com",
                1, "1f0d5e5e-3c4a-4d7e-9a3e-0a1b2c3d4e01"),
            Create("GitHub API",
                "api.github.com;uploads.github.com;collector.github.com",
                2, "1f0d5e5e-3c4a-4d7e-9a3e-0a1b2c3d4e02"),
            Create("GitHub Raw",
                "raw.githubusercontent.com;gist.githubusercontent.com;gist.github.com",
                3, "1f0d5e5e-3c4a-4d7e-9a3e-0a1b2c3d4e03"),
            Create("GitHub Releases",
                "objects.githubusercontent.com;objects-origin.githubusercontent.com;codeload.github.com;release-assets.githubusercontent.com",
                4, "1f0d5e5e-3c4a-4d7e-9a3e-0a1b2c3d4e04"),
            Create("GitHub Assets",
                "github.githubassets.com;avatars.githubusercontent.com;camo.githubusercontent.com;user-images.githubusercontent.com;private-user-images.githubusercontent.com;media.githubusercontent.com",
                5, "1f0d5e5e-3c4a-4d7e-9a3e-0a1b2c3d4e05"),
        };
    }

    /// <summary>
    /// 内置 GitHub 加速项目组。
    /// </summary>
    public static AccelerateProjectGroupDTO CreateGitHubGroup()
    {
        return new AccelerateProjectGroupDTO
        {
            Name = GitHubGroupName,
            Items = CreateGitHubProjects().ToList(),
            IconUrl = null,
            Order = 1,
            Checked = true,
            ThreeStateEnable = true,
        };
    }

    /// <summary>
    /// 内置加速项目组集合（每次调用返回新实例）。
    /// </summary>
    public static IReadOnlyList<AccelerateProjectGroupDTO> CreateGroups()
    {
        return new[] { CreateGitHubGroup() };
    }
}
