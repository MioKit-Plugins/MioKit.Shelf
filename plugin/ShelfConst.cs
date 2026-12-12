namespace MioKit.Shelf;

public static class ShelfConst
{
    public const string PluginId = "miokit.shelf";
    public const string PluginTypeId = "6B926495-B390-4941-AA68-B308BC8E26A6";
    public static readonly Guid PluginType = Guid.Parse(PluginTypeId);

    public const string GroupId = PluginId + ".commands";
    public const string GroupTypeId = "7869F5EB-E4CA-4567-9BFE-821E52894AFB";
    public static readonly Guid GroupType = Guid.Parse(GroupTypeId);
    public const string CommandTypeId = "849D4B24-1FFB-450F-8A9C-115036F5D236";
    public static readonly Guid CommandType = Guid.Parse(CommandTypeId);

    public const string Open = PluginId + ".open";
    public const string Files = PluginId + ".files";
    public const string Text = PluginId + ".text";
    public const string Images = PluginId + ".images";
    public const string CaptureFiles = PluginId + ".capture-files";
    public const string CaptureClipboard = PluginId + ".capture-clipboard";
    public const string ToggleHandle = PluginId + ".handle";
    public const string CopyNext = PluginId + ".copy-next";
}
