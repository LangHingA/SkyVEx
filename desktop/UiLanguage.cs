using System.Globalization;
using Avalonia.Controls;

namespace SkyVEx.Desktop;

internal static class UiLanguage
{
    public static string Code { get; private set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh" : "en";
    public static string Pick(string zh, string en) => Code == "zh" ? zh : en;

    public static void Apply(IResourceDictionary resources, string code)
    {
        Code = code;
        resources["FolderButtonSize"] = code == "zh" ? 18d : 16d;
        resources["HintSize"] = code == "zh" ? 24d : 19d;
        resources["UiHint"] = Pick("设置在这里打开", "Open settings here");
        resources["UiCloseHint"] = Pick("关闭设置提示", "Dismiss settings tip");
        resources["UiOpenSettings"] = Pick("打开设置", "Open settings");
        resources["UiSettings"] = Pick("设置", "Settings");
        resources["UiGame"] = Pick("游戏目录", "Game folder");
        resources["UiOpenArchive"] = Pick("打开 APK 或 ZIP", "Open APK or ZIP");
        resources["UiBrowseGame"] = Pick("浏览游戏目录", "Browse game folder");
        resources["UiScan"] = Pick("扫描", "Scan");
        resources["UiOutput"] = Pick("导出目录", "Output folder");
        resources["UiOpenFolder"] = Pick("打开目录", "Open folder");
        resources["UiOpenOutput"] = Pick("打开导出目录", "Open output folder");
        resources["UiBrowseOutput"] = Pick("浏览导出目录", "Browse output folder");
        resources["UiExport"] = Pick("导出", "Export");
        resources["UiTerrain"] = Pick("地形", "Terrain");
        resources["UiModels"] = Pick("模型", "Models");
        resources["UiTextures"] = Pick("贴图", "Textures");
        resources["UiAudio"] = Pick("音频", "Audio");
        resources["UiSearch"] = Pick("搜索资源", "Search assets");
        resources["UiGroup"] = Pick("资源分组", "Asset group");
        resources["UiSelectAll"] = Pick("全选", "Select all");
        resources["UiSelectTip"] = Pick("全选或取消当前筛选范围内的资源，包括折叠项", "Select or clear all matches, including collapsed items");
        resources["UiList"] = Pick("资源列表", "Assets");
        resources["UiGroupTip"] = Pick("勾选或取消整组，包括搜索结果以外的资源", "Select or clear the entire group, including hidden results");
        resources["UiCheckTip"] = Pick("加入或移出导出清单", "Include in export");
        resources["UiInfo"] = Pick("资源信息", "Asset info");
        resources["UiCopy"] = Pick("复制路径", "Copy path");
        resources["UiSeek"] = Pick("播放进度", "Playback position");
        resources["UiPlay"] = Pick("播放", "Play");
        resources["UiStop"] = Pick("停止", "Stop");
        resources["UiVolume"] = Pick("音量", "Volume");
        resources["UiPreviewVolume"] = Pick("试听音量", "Preview volume");
        resources["UiView"] = Pick("3D 视图", "3D view");
        resources["UiWire"] = Pick("线框", "Wireframe");
        resources["UiReset"] = Pick("复位", "Reset");
        resources["UiControls"] = Pick("中键旋转 · Shift＋中键平移 · 滚轮缩放 · 小键盘 1/3/7 切换视图，. 聚焦", "MMB orbit · Shift + MMB pan · Wheel zoom · Numpad 1/3/7 views · . focus");
        resources["UiInspector"] = Pick("导出设置面板", "Export options");
        resources["UiOptions"] = Pick("导出设置", "Export options");
        resources["UiCount"] = Pick("待导出 0 项", "0 selected");
        resources["UiCountTip"] = Pick("所有分类中已勾选的资源，包含已折叠或被筛选隐藏的条目", "Includes checked assets across all categories, even when hidden");
        resources["UiMaterials"] = Pick("包含材质", "Include materials");
        resources["UiIncludeTextures"] = Pick("包含纹理", "Include textures");
        resources["UiMarkers"] = Pick("导出标记", "Export markers");
        resources["UiScanMarkers"] = Pick("扫描标记类名", "Scan markers");
        resources["UiClasses"] = Pick("标记类名", "Marker classes");
        resources["UiLoading"] = Pick("正在检查解析模块…", "Checking parsers…");
        resources["UiCancel"] = Pick("取消操作", "Cancel");
        resources["UiCancelTask"] = Pick("取消当前操作", "Cancel current task");
        resources["UiParsers"] = Pick("解析模块", "Parsers");
        resources["UiMode"] = Pick("解析执行方式", "Parser runtime");
        resources["UiNative"] = Pick("C#（内置解析器）", "C# (built-in)");
        resources["UiNativeHint"] = Pick("地形和模型解析器随软件提供。切到 Python 可管理外部脚本。", "Terrain and model parsers are built in. Switch to Python to manage external scripts.");
        resources["UiPythonCheck"] = Pick("正在从 PATH 检测 Python…", "Looking for Python on PATH…");
        resources["UiFolder"] = Pick("外部 Python 解析模块目录", "Python parser folder");
        resources["UiBrowse"] = Pick("浏览", "Browse");
        resources["UiChooseFolder"] = Pick("选择解析模块目录", "Choose parser folder");
        resources["UiFolderHint"] = Pick("浏览并选择可信的 Python 模块目录，软件会自动刷新解析器列表。", "Choose a trusted folder to refresh the list of Python parsers.");
        resources["UiOpenModules"] = Pick("打开模块目录", "Open folder");
        resources["UiRefresh"] = Pick("刷新模块", "Refresh");
        resources["UiTerrainTitle"] = Pick("地形与关卡几何（.meshes）", "Terrain and levels (.meshes)");
        resources["UiTerrainModule"] = Pick("地形解析模块", "Terrain parser");
        resources["UiTest"] = Pick("测试所选模块", "Test parser");
        resources["UiTestTerrain"] = Pick("测试所选地形解析模块", "Test selected terrain parser");
        resources["UiImport"] = Pick("导入脚本…", "Import…");
        resources["UiImportTerrain"] = Pick("导入地形解析脚本", "Import terrain script");
        resources["UiModelTitle"] = Pick("独立模型（.mesh）", "Models (.mesh)");
        resources["UiModelModule"] = Pick("模型解析模块", "Model parser");
        resources["UiTestModel"] = Pick("测试所选模型解析模块", "Test selected model parser");
        resources["UiImportModel"] = Pick("导入模型解析脚本", "Import model script");
        resources["UiDependencies"] = Pick("正在检查依赖…", "Checking dependencies…");
        resources["UiConsole"] = Pick("指令控制台", "Console");
        resources["UiLog"] = Pick("输出日志", "Output log");
        resources["UiHelp"] = Pick("输入 help 查看可用指令", "Type help for commands");
        resources["UiCommand"] = Pick("控制台指令", "Console command");
        resources["UiRun"] = Pick("执行", "Run");
    }
}
