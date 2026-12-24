# Bangumi Lite — Emby 插件

Bangumi Lite 是一个 Emby 元数据插件，用于从 [bgm.tv](https://bgm.tv) 获取中文番剧的元数据与图片，并支持将播放进度同步到 Bangumi。

> 本项目 fork 自 [kookxiang/jellyfin-plugin-bangumi](https://github.com/kookxiang/jellyfin-plugin-bangumi)，仅维护 Emby 插件部分。

## 主要功能

- **自定义 Bangumi OAuth 应用**：配置页提供创建引导与当前服务的回调地址复制按钮，填入自己的 App ID 和 App Secret 即可走完整 OAuth 授权与自动续期；两项均留空时回退到插件默认应用。
- **手动填入 Access Token**：在配置页直接粘贴从 Bangumi 官网生成的 Access Token 完成绑定，跳过 OAuth 跳转；该方式不支持自动续期。
- **内置 HTTP 代理**：留空时不启用代理，填写后插件发出的元数据、OAuth、令牌刷新和封面图片下载请求都会经过该代理。
- **图片反代地址**：将封面图片域名 `lain.bgm.tv` 替换为自定义反代地址，支持子路径与端口；配置后旧条目地址会在 Emby 启动时自动迁移。
- **在线更新**：从 GitHub Releases 检查最新版本并下载 `Emby.Plugin.Bangumi.dll`，替换后重启 Emby 生效；可选填 GitHub Token 提高 API 限额。
- **集号回卷匹配**：Bangumi 使用跨季连续编号时，本地按本季编号或绝对编号命名均可正常刮削。
- **API 响应缓存**：同一轮刮削内复用相同的 Bangumi API 响应，默认缓存 60 秒，可通过 `EnableApiCache` 和 `ApiCacheTtlSeconds` 调整。
- **离线数据库**：支持下载 `bangumi/Archive` 官方离线库，提供关闭、离线优先、仅离线三种模式，支持多线程分段下载、进度显示与每 14 天自动更新。离线库不包含图片，封面与演员图仍需联网获取。
- **操作日志**：默认关闭，在配置页「日志」标签开启后记录关键操作与外部请求，仅保存在内存中，最多 1000 条。

## 安装

要求 **Emby 4.9.0.33 及以上版本**。

1. 从本仓库的 GitHub Releases 页面下载 `Emby.Plugin.Bangumi.dll`。
2. 将 DLL 放入 `Emby 数据目录/plugins/`。
3. 重启 Emby。

## 配置说明

### OAuth 应用配置

共用默认应用在某些域名或端口下会触发 `redirect_uri_mismatch`，建议创建自己的应用：

1. 打开 Bangumi 开发者平台 `bgm.tv/dev/app` 创建一个应用。
2. 回调地址填写配置页中显示的完整地址，格式为 `你的 Emby 地址/Bangumi/OAuth`。
3. 将生成的 App ID 和 App Secret 填入配置页并保存，然后点击「授权登录 Bangumi」。

如果无法打开 OAuth 授权页，也可在「账号授权」中直接粘贴从 [Access Token 生成页面](https://next.bgm.tv/demo/access-token/create) 获取的 Token。

### 图片与代理

插件封面提供器通过 `IDynamicImageProvider` 使用插件自身的 `HttpClient` 下载图片并交给 Emby 保存为本地图片：

- 只配 HTTP 代理：元数据、OAuth、令牌刷新和封面图片下载均走该代理。
- 只配图片反代地址：将 `lain.bgm.tv` 替换为反代域名后直连下载。
- 两项都配：先替换为反代域名，再经 HTTP 代理请求。
- 两项都留空：直连 `lain.bgm.tv`。

新条目自动按上述规则下载；已有封面的旧条目需要执行「刷新元数据 → 替换所有图片」才会重新下载。若 Emby 运行在 Docker 中，代理地址填写宿主机 IP 而非 `127.0.0.1`。

### 目录类型与本地覆盖

在媒体库目录配置中选择 `Auto`、`Normal` 或 `Special`，或在视频目录的 `bangumi.ini` 中指定：

```ini
[Bangumi]
Type=Normal
```

`Auto` 保留自动识别，`Normal` 强制作为正片，`Special` 强制作为特典。按文件名覆盖条目 ID、集数偏移等配置请参阅上游 Wiki：[额外配置文件](https://github.com/kookxiang/jellyfin-plugin-bangumi/wiki/%E9%A2%9D%E5%A4%96%E9%85%8D%E7%BD%AE%E6%96%87%E4%BB%B6)。

## 构建与发布

仓库通过 `.github/workflows/release.yml` 在线编译并发布到 GitHub Releases，不再把编译产物提交到仓库目录：

- 推送形如 `v1.11.2.8` 的标签会自动触发编译并发布对应版本的 `Emby.Plugin.Bangumi.dll`。
- 也可在 GitHub Actions 页面手动触发 `workflow_dispatch`，版本号默认取自 `Directory.Build.props`。

本地手动编译：

```sh
dotnet build Emby.Plugin.Bangumi/Emby.Plugin.Bangumi.csproj -c Release
```

产物位于 `Emby.Plugin.Bangumi/bin/Release/net6.0/Emby.Plugin.Bangumi.dll`。

## 致谢

感谢 [kookxiang/jellyfin-plugin-bangumi](https://github.com/kookxiang/jellyfin-plugin-bangumi) 提供的原始实现。
