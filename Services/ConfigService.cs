using System.IO;
using System.Text.Json;
using MinimalDock.Models;

namespace MinimalDock.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _configPath;

    public ConfigService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "MinimalDock");
        Directory.CreateDirectory(dir);
        _configPath = Path.Combine(dir, "config.json");
    }

    public DockConfig Load()
    {
        if (File.Exists(_configPath))
        {
            try
            {
                var json = File.ReadAllText(_configPath);
                var config = JsonSerializer.Deserialize<DockConfig>(json, JsonOptions);
                if (config is not null)
                {
                    config.Scale = Math.Clamp(config.Scale, 0.75, 1.40);
                    if (config.PinnedApps.Count > 0)
                    {
                        bool migrated = false;
                        foreach (var app in config.PinnedApps)
                        {
                            if (string.Equals(Path.GetExtension(app.Path), ".lnk", StringComparison.OrdinalIgnoreCase) &&
                                File.Exists(app.Path))
                            {
                                var resolved = ShortcutResolver.Resolve(app.Path);
                                if (!string.Equals(resolved.TargetPath, app.Path, StringComparison.OrdinalIgnoreCase))
                                {
                                    app.Path = resolved.TargetPath;
                                    if (string.IsNullOrWhiteSpace(app.Arguments))
                                        app.Arguments = resolved.Arguments;
                                    migrated = true;
                                }
                            }
                        }

                        if (migrated)
                            Save(config);

                        return config;
                    }
                }
            }
            catch
            {
                // Falls back to default config if corrupted
            }
        }

        var defaultConfig = CreateDefaultConfig();
        Save(defaultConfig);
        return defaultConfig;
    }

    public void Save(DockConfig config)
    {
        config.Scale = Math.Clamp(config.Scale, 0.75, 1.40);
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_configPath, json);
    }

    private static DockConfig CreateDefaultConfig()
    {
        var config = new DockConfig { Scale = 1.0 };
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sysDir = Environment.SystemDirectory;
        var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new (string Name, string Path)[]
        {
            ("Explorador de Arquivos", Path.Combine(winDir, "explorer.exe")),
            ("Google Chrome", Path.Combine(progFiles, "Google", "Chrome", "Application", "chrome.exe")),
            ("Google Chrome", Path.Combine(progFilesX86, "Google", "Chrome", "Application", "chrome.exe")),
            ("Microsoft Edge", Path.Combine(progFilesX86, "Microsoft", "Edge", "Application", "msedge.exe")),
            ("VS Code", Path.Combine(localAppData, "Programs", "Microsoft VS Code", "Code.exe")),
            ("Terminal", Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe")),
            ("Bloco de Notas", Path.Combine(sysDir, "notepad.exe")),
            ("Calculadora", Path.Combine(sysDir, "calc.exe")),
            ("Paint", Path.Combine(sysDir, "mspaint.exe"))
        };

        var addedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, path) in candidates)
        {
            if (addedNames.Contains(name))
                continue;

            if (File.Exists(path))
            {
                config.PinnedApps.Add(new PinnedAppItem
                {
                    Name = name,
                    Path = path
                });
                addedNames.Add(name);
            }
        }

        return config;
    }
}
