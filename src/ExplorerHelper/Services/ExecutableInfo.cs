using System.Diagnostics;
using System.IO;

namespace ExplorerHelper.Services;

/// <summary>
/// What a program says about itself in its version resource: "Firefox Installer · Mozilla
/// Corporation · 128.0". An installer's file name is often a hash or "setup (3).exe", so this
/// line is what tells you whether to keep it.
/// </summary>
public static class ExecutableInfo
{
    private static readonly string[] Extensions = [".exe", ".dll", ".msi", ".sys", ".scr", ".cpl", ".ocx"];

    /// <summary>True for the file types that can carry a version resource.</summary>
    public static bool Applies(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The summary line for a program, or null when it carries no version resource.</summary>
    public static string? Describe(string path)
    {
        if (!Applies(path))
            return null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return Format(info.FileDescription, info.ProductName, info.CompanyName, info.ProductVersion ?? info.FileVersion);
        }
        catch
        {
            // Unreadable or not a PE file: the name and size still show.
            return null;
        }
    }

    /// <summary>
    /// Joins the parts that are present. The description wins over the product name, since
    /// "Setup" products share one name across every installer a vendor ships. A version that
    /// is only zeroes says nothing and is dropped.
    /// </summary>
    public static string? Format(string? description, string? product, string? company, string? version)
    {
        var title = Clean(description) ?? Clean(product);
        var parts = new List<string>(3);
        if (title is not null)
            parts.Add(title);
        if (Clean(company) is { } c && !string.Equals(c, title, StringComparison.OrdinalIgnoreCase))
            parts.Add(c);
        if (Clean(version) is { } v && v.Trim('0', '.', ',', ' ').Length > 0)
            parts.Add(v);
        return parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string? Clean(string? s)
    {
        var trimmed = s?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
