namespace ModTranslator.Domain.Plugins;

/// <summary>
/// Indexed virtual file metadata inside a read-only game archive (<c>.BSA</c>, future <c>.BA2</c>/<c>.PAK</c>).
/// </summary>
public sealed record ArchiveEntryInfo(
    string VirtualPath,
    long CompressedSize,
    bool IsCompressed);

/// <summary>
/// Active read-only session over an opened game archive.
/// </summary>
public interface IArchiveSession : IDisposable
{
    string ArchivePath { get; }

    /// <summary>Returns all indexed virtual file paths inside the archive.</summary>
    IReadOnlyList<ArchiveEntryInfo> ListEntries();

    /// <summary>Extracts the decompressed bytes of a virtual archive path.</summary>
    byte[] ReadEntryBytes(string virtualPath);
}

/// <summary>
/// Pluggable archive reader contract decoupling <c>.BSA</c> and future archive formats from consumers.
/// </summary>
public interface IArchivePlugin
{
    string PluginId { get; }
    IReadOnlyList<string> SupportedExtensions { get; }

    /// <summary>Returns <c>true</c> if this plugin recognizes the archive extension or magic bytes.</summary>
    bool CanOpen(string archivePath, ReadOnlySpan<byte> magicBytes);

    /// <summary>Opens a disposable read-only archive session.</summary>
    IArchiveSession OpenSession(string archivePath);
}
