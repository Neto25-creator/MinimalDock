using System.IO;
using System.Runtime.InteropServices;

namespace MinimalDock.Services;

public sealed record ResolvedShortcut(
    string TargetPath,
    string Arguments,
    string? IconPath,
    int IconIndex);

public static class ShortcutResolver
{
    public static ResolvedShortcut Resolve(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return new ResolvedShortcut(path, string.Empty, null, 0);

        object? shellObj = null;
        object? shortcutObj = null;

        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return new ResolvedShortcut(path, string.Empty, null, 0);

            shellObj = Activator.CreateInstance(shellType);
            if (shellObj is null)
                return new ResolvedShortcut(path, string.Empty, null, 0);

            dynamic shell = shellObj;
            shortcutObj = shell.CreateShortcut(path);
            if (shortcutObj is null)
                return new ResolvedShortcut(path, string.Empty, null, 0);

            dynamic shortcut = shortcutObj;
            string target = (string?)shortcut.TargetPath ?? string.Empty;
            string args = (string?)shortcut.Arguments ?? string.Empty;
            string iconLoc = (string?)shortcut.IconLocation ?? string.Empty;

            string? iconPath = null;
            int iconIndex = 0;
            if (!string.IsNullOrWhiteSpace(iconLoc))
            {
                var parts = iconLoc.Split(',');
                var candidateIcon = Environment.ExpandEnvironmentVariables(parts[0].Trim());
                if (!string.IsNullOrWhiteSpace(candidateIcon) && File.Exists(candidateIcon))
                {
                    iconPath = candidateIcon;
                    if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int idx))
                        iconIndex = idx;
                }
            }

            if (!string.IsNullOrWhiteSpace(target))
            {
                target = Environment.ExpandEnvironmentVariables(target);
                if (File.Exists(target) || Directory.Exists(target))
                    return new ResolvedShortcut(target, args, iconPath, iconIndex);
            }

            return new ResolvedShortcut(path, args, iconPath, iconIndex);
        }
        catch
        {
            return new ResolvedShortcut(path, string.Empty, null, 0);
        }
        finally
        {
            if (shortcutObj is not null)
                try { Marshal.FinalReleaseComObject(shortcutObj); } catch { }
            if (shellObj is not null)
                try { Marshal.FinalReleaseComObject(shellObj); } catch { }
        }
    }
}
