using System.Text.Json.Serialization;

namespace Veylit.Models;

/// <summary>
/// Persisted shortcut entry for the Link Vault tab.
/// </summary>
public sealed class LinkItem
{
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public string Monogram { get; set; } = string.Empty;
    public string AccentHex { get; set; } = "#FF38BDF8";

    // Backward compatibility when loading older data.json entries that used Target/Subtitle.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Target
    {
        get => null;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(Url))
            {
                Url = value;
            }
        }
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Subtitle
    {
        get => null;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(Domain))
            {
                Domain = value;
            }
        }
    }
}
