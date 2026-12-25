// 窗口和菜单使用 DisplayName。旧更新器会逐字校验主程序和 CLI 的 ProductName，
// 因此这两个文件的版本资源、原有文件名和进程通信标识需要兼容旧安装。
internal static class ProductInfo {
    internal const string DisplayName = "Clash AI Route";
    internal const string LegacyName = "Mihomo AI Route";
    internal const string UpdateMutex = @"Local\MihomoAIRoute.Updater";
}
