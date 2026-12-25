using System.Text.RegularExpressions;

namespace SkyVEx.Desktop;

internal sealed record ResourceGroup(string Key, string Name, ResourceAsset[] Items, bool IsAll = false)
{
    public override string ToString() => $"{Name}（{Items.Length:N0}）";
}

internal static class ResourceGroups
{
    private static readonly Dictionary<string, string> SceneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dawn"] = "晨岛", ["prairie"] = "云野", ["rain"] = "雨林",
        ["sunset"] = "霞谷", ["dusk"] = "暮土", ["night"] = "禁阁",
        ["storm"] = "伊甸", ["initial"] = "公共场景"
    };
    private static readonly Regex ModelPrefix = new(@"^[A-Z]+(?=[A-Z][a-z])|^[A-Z]?[a-z]+|^[A-Z]+");

    public static ResourceGroup[][] Build(ResourceCatalog catalog) =>
        Enumerable.Range(0, 4).Select<int, ResourceGroup[]>(category =>
        {
            ResourceAsset[] items = catalog.Items.Where(item => item.Category == category).ToArray();
            if (items.Length == 0) return [];
            var groups = items.GroupBy(GroupKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ResourceGroup(group.Key, GroupName(category, group.Key, catalog.Root), group.ToArray()))
                .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var duplicates = groups.GroupBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [new ResourceGroup("", "全部资源", items, IsAll: true), .. groups.Select(group =>
                duplicates.Contains(group.Name) ? group with
                {
                    Name = $"{group.Name} · {RelativeDirectory(Path.GetDirectoryName(group.Key)!, catalog.Root)}"
                } : group)];
        }).ToArray();

    private static string GroupKey(ResourceAsset item)
    {
        string folder = Path.GetDirectoryName(item.Path) ?? "";
        return item.Category switch
        {
            0 => SceneFolder(folder),
            1 => ModelPrefix.Match(item.Name) is { Success: true } match ? match.Value : "其他模型",
            2 => folder,
            _ => item.Path
        };
    }

    private static string SceneFolder(string folder)
    {
        for (var parent = new DirectoryInfo(folder); parent?.Parent != null; parent = parent.Parent)
        {
            if (parent.Name.Equals("Levels", StringComparison.OrdinalIgnoreCase)
                && parent.Parent.Name.Equals("Data", StringComparison.OrdinalIgnoreCase))
                return parent.Parent.Parent?.FullName ?? folder;
        }
        return folder;
    }

    private static string GroupName(int category, string key, string? root) => category switch
    {
        0 => SceneNames.GetValueOrDefault(Path.GetFileName(key), Path.GetFileName(key)),
        2 => RelativeDirectory(key, root),
        3 => Path.GetFileName(key)[..^".streams.bank".Length],
        _ => key
    };

    private static string RelativeDirectory(string folder, string? root)
    {
        string relative = string.IsNullOrEmpty(root) ? Path.GetFileName(folder) : Path.GetRelativePath(root, folder);
        return relative is "." or "" ? "资源根目录" : relative;
    }

    public static ResourceAsset[] Filter(ResourceGroup? group, string query) =>
        group?.Items.Where(asset => asset.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || asset.File.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray() ?? [];
}
