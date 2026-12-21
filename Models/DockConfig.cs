namespace MinimalDock.Models;

public sealed class DockConfig
{
    public double Scale { get; set; } = 1.0;
    public bool ShowOnAllMonitors { get; set; } = false;
    public List<PinnedAppItem> PinnedApps { get; set; } = new();
}

public sealed class PinnedAppItem
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
}
