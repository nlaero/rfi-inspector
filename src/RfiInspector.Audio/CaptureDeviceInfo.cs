namespace RfiInspector.Audio;

/// <summary>
/// Immutable snapshot of a WASAPI capture endpoint suitable for UI binding.
/// </summary>
public sealed class CaptureDeviceInfo
{
    public CaptureDeviceInfo(string id, string friendlyName, bool isDefault)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        FriendlyName = friendlyName ?? throw new ArgumentNullException(nameof(friendlyName));
        IsDefault = isDefault;
    }

    public string Id { get; }

    public string FriendlyName { get; }

    public bool IsDefault { get; }

    public override string ToString() =>
        IsDefault ? $"{FriendlyName} (Default)" : FriendlyName;
}
