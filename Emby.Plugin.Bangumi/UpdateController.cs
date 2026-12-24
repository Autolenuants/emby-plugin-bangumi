using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Emby.Plugin.Bangumi.Proxy;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;

namespace Emby.Plugin.Bangumi;

[Route("/Bangumi/Update/Check", "GET")]
public class UpdateCheckRequest : IReturnVoid
{
    /// <summary>是否联网检查远程版本（false 时只返回当前版本）。</summary>
    public bool remote { get; set; } = true;
}

[Route("/Bangumi/Update/Apply", "POST")]
public class UpdateApplyRequest : IReturnVoid
{
}

/// <summary>
/// 插件在线更新，读取 GitHub Releases 最新版本并下载 DLL 资产。
/// </summary>
[Authenticated]
public class UpdateController(ILogger log) : IService, IRequiresRequest
{
    private const string Repo = "Autolenuants/emby-plugin-bangumi";
    private const string DllName = "Emby.Plugin.Bangumi.dll";

    public IRequest Request { get; set; } = null!;

    public async Task Get(UpdateCheckRequest request)
    {
        var current = GetCurrentVersion();
        string? latestVersion = null;
        string? downloadUrl = null;
        var hasUpdate = false;
        string? error = null;

        if (request.remote)
        {
            try
            {
                var (latest, downloadUrlCandidate) = await GetLatestVersion();
                if (latest is null || string.IsNullOrEmpty(downloadUrlCandidate))
                {
                    error = "无法获取远程版本（网络或代理不可用）";
                }
                else
                {
                    latestVersion = latest.ToString();
                    downloadUrl = downloadUrlCandidate;
                    hasUpdate = latest > current;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                log.Error($"Bangumi 检查更新失败: {ex.Message}");
            }
        }

        if (request.remote)
            PluginLog.Write("插件更新",
                error == null ? $"检测更新：当前 {current}，最新 {latestVersion ?? "-"}" : $"检测更新失败：{error}",
                error == null);

        await WriteJson(new
        {
            CurrentVersion = current.ToString(),
            LatestVersion = latestVersion,
            HasUpdate = hasUpdate,
            DownloadUrl = downloadUrl,
            Error = error
        });
    }

    public async Task Post(UpdateApplyRequest request)
    {
        bool success = false;
        string message;
        string? version = null;
        try
        {
            var current = GetCurrentVersion();
            var (latest, downloadUrl) = await GetLatestVersion();
            if (latest is null || string.IsNullOrEmpty(downloadUrl))
            {
                message = "无法获取远程版本（网络或代理不可用）";
            }
            else if (latest <= current)
            {
                message = $"已是最新版本 {current}";
            }
            else
            {
                var bytes = await TryDownloadDll(downloadUrl);
                if (bytes is null)
                {
                    message = "下载失败：无法从任何源获取到有效 DLL（可能被网络代理拦截）";
                }
                else
                {
                    var target = ResolvePluginDllPath();
                    if (string.IsNullOrEmpty(target))
                    {
                        message = "无法定位当前插件 DLL 路径";
                    }
                    else
                    {
                        var dir = Path.GetDirectoryName(target)!;
                        var temp = Path.Combine(dir, DllName + ".new");
                        await File.WriteAllBytesAsync(temp, bytes);
                        if (!VerifyDllVersion(temp, latest))
                        {
                            try
                            {
                                File.Delete(temp);
                            }
                            catch
                            {
                                // 忽略
                            }

                            message = $"下载的 DLL 版本与目标 {latest} 不一致，已取消替换（可能下载到了错误文件）";
                        }
                        else
                        {
                            try
                            {
                                File.Copy(target, target + ".bak", true);
                            }
                            catch
                            {
                                // 备份失败不阻断
                            }

                            File.Move(temp, target, true);
                            log.Info($"Bangumi 插件已更新到 {latest}，等待重启 Emby 生效。");
                            success = true;
                            version = latest.ToString();
                            message = "已下载并替换插件，请重启 Emby 生效";
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            message = ex.Message;
            log.Error($"Bangumi 应用更新失败: {ex.Message}");
        }

        PluginLog.Write("插件更新", message, success);
        await WriteJson(new { Success = success, Message = message, Version = version });
    }

    private async Task WriteJson(object body)
    {
        var response = Request.Response;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        response.StatusCode = (int)HttpStatusCode.OK;
        response.ContentType = "application/json; charset=utf-8";
        await response.OutputWriter.WriteAsync(bytes);
        await response.CompleteAsync();
    }

    private static Version GetCurrentVersion()
    {
        return Plugin.Instance?.Version ?? new Version(0, 0, 0, 0);
    }

    /// <summary>
    /// 校验下载到的 DLL 的 FileVersion 是否等于目标版本，避免下到半包/错版本把插件替换坏。
    /// 无法读取版本信息时按通过处理（不阻断）。
    /// </summary>
    private static bool VerifyDllVersion(string path, Version? expected)
    {
        if (expected is null)
            return true;
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            if (Version.TryParse(info.FileVersion, out var actual))
                return actual == expected;
        }
        catch
        {
            // 忽略
        }

        return true;
    }

    /// <summary>
    /// 定位当前插件 DLL 的实际文件路径。Emby 常把插件 DLL 读入内存加载，Assembly.Location 可能为空，
    /// 因此优先用插件目录 IApplicationPaths.PluginsPath 拼接文件名。
    /// </summary>
    private static string? ResolvePluginDllPath()
    {
        var pluginsPath = Plugin.PluginsPath;
        if (!string.IsNullOrEmpty(pluginsPath))
        {
            var candidate = Path.Combine(pluginsPath, DllName);
            if (File.Exists(candidate))
                return candidate;
        }

        try
        {
            var location = Plugin.Instance?.GetType().Assembly.Location;
            if (!string.IsNullOrEmpty(location) && File.Exists(location))
                return location;
        }
        catch
        {
            // 忽略
        }

        return null;
    }

    /// <summary>给 GitHub API 请求加 UA/Accept/Token，并禁用缓存。</summary>
    private static void ApplyGithubHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        var token = Plugin.Instance?.Configuration?.GithubToken;
        if (!string.IsNullOrWhiteSpace(token))
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    /// <summary>
    /// 通过 GitHub Releases API 获取最新正式版版本号与 DLL 下载地址。
    /// </summary>
    private static async Task<(Version? Version, string? DownloadUrl)> GetLatestVersion()
    {
        using var client = CreateUpdateHttpClient(TimeSpan.FromSeconds(30));
        ApplyGithubHeaders(client);
        var apiJson = await client.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        using var doc = JsonDocument.Parse(apiJson);
        var root = doc.RootElement;

        var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
        var verText = tagName?.TrimStart('v', 'V');
        if (string.IsNullOrWhiteSpace(verText) || !Version.TryParse(verText, out var version))
            return (null, null);

        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                if (!string.Equals(name, DllName, StringComparison.OrdinalIgnoreCase))
                    continue;
                downloadUrl = asset.TryGetProperty("browser_download_url", out var urlEl) ? urlEl.GetString() : null;
                break;
            }
        }

        return (version, downloadUrl);
    }

    /// <summary>
    /// 从 GitHub Release 资产地址下载 DLL，校验 MZ 头。
    /// </summary>
    private static async Task<byte[]?> TryDownloadDll(string downloadUrl)
    {
        try
        {
            using var client = CreateUpdateHttpClient(TimeSpan.FromMinutes(5));
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
            client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
            var bytes = await client.GetByteArrayAsync(downloadUrl);
            if (bytes.Length >= 1024 && bytes[0] == 0x4D && bytes[1] == 0x5A)
                return bytes;
        }
        catch
        {
            // 下载失败返回 null
        }

        return null;
    }

    /// <summary>
    /// 更新专用 HttpClient：使用插件配置的 HTTP 代理；未配置时直连（与插件其它请求保持一致）。
    /// </summary>
    private static HttpClient CreateUpdateHttpClient(TimeSpan timeout)
    {
        var config = Plugin.Instance?.Configuration;
        var proxy = ProxySettings.Parse(config?.ProxyServerUrl);
        var useSystemProxy = !proxy.HasProxy && (config?.UseSystemProxy ?? false);
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            UseProxy = proxy.HasProxy || useSystemProxy,
            Proxy = proxy.HasProxy ? proxy.CreateWebProxy() : null
        };

        var client = new HttpClient(handler, true) { Timeout = timeout };
        var version = Plugin.Instance?.Version?.ToString() ?? "0.0.0.0";
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Emby.Plugin.Bangumi", version));
        return client;
    }
}
