namespace ModTranslator.Domain.Models;

/// <summary>
/// Canonical master-independent Bethesda record identifier formatted as <c>PluginName:LocalHex6</c>.
/// </summary>
public readonly record struct FormKey(string PluginName, uint LocalId)
{
    #region Formatting & Parsing

    /// <summary>
    /// Returns the canonical colon-delimited string representation (<c>PluginName:XXXXXX</c>).
    /// </summary>
    public override string ToString() => $"{PluginName}:{LocalId:X6}";

    /// <summary>
    /// Formats this <see cref="FormKey"/> in Dynamic String Distributor (DSD) <c>0xXXXXXX|PluginName</c> syntax.
    /// </summary>
    public string ToDsdFormId() => $"0x{LocalId:X6}|{PluginName}";

    /// <summary>
    /// Resolves a raw 32-bit plugin FormID against the plugin's <c>TES4:MAST</c> list.
    /// </summary>
    public static FormKey FromRawFormId(uint rawFormId, IReadOnlyList<string> masters, string selfPluginName)
    {
        int masterIndex = (int)((rawFormId >> 24) & 0xFF);
        uint localId = rawFormId & 0x00FFFFFF;
        string owner = masterIndex < masters.Count ? masters[masterIndex] : selfPluginName;
        return new FormKey(owner, localId);
    }

    /// <summary>
    /// Parses a canonical <c>PluginName:LocalHex6</c> string into a <see cref="FormKey"/>.
    /// </summary>
    public static bool TryParse(string value, out FormKey formKey)
    {
        int sep = value.LastIndexOf(':');
        if (sep <= 0 || sep >= value.Length - 1)
        {
            formKey = default;
            return false;
        }

        string plugin = value[..sep];
        if (uint.TryParse(value[(sep + 1)..], System.Globalization.NumberStyles.HexNumber, null, out uint localId))
        {
            formKey = new FormKey(plugin, localId & 0x00FFFFFF);
            return true;
        }

        formKey = default;
        return false;
    }

    #endregion
}
