using System.Text;
using ModTranslator.Binary.Bethesda.Archives;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Binary.Bethesda.Plugins;

/// <summary>
/// <see cref="IArchivePlugin"/> implementation backed by the clean-room <see cref="BsaArchiveReader"/>.
/// </summary>
public sealed class BsaArchivePlugin : IArchivePlugin
{
    public string PluginId => "bethesda-bsa";
    public IReadOnlyList<string> SupportedExtensions { get; } = [".bsa"];

    public bool CanOpen(string archivePath, ReadOnlySpan<byte> magicBytes)
    {
        if (magicBytes.Length >= 4 && Encoding.ASCII.GetString(magicBytes[..4]) == "BSA\0")
            return true;

        return archivePath.EndsWith(".bsa", StringComparison.OrdinalIgnoreCase);
    }

    public IArchiveSession OpenSession(string archivePath) => new BsaArchiveSession(archivePath);

    private sealed class BsaArchiveSession : IArchiveSession
    {
        private readonly BsaArchiveReader _reader;
        public string ArchivePath { get; }

        public BsaArchiveSession(string archivePath)
        {
            ArchivePath = archivePath;
            _reader = BsaArchiveReader.Open(archivePath);
        }

        public IReadOnlyList<ArchiveEntryInfo> ListEntries() =>
            _reader.FilePaths.Select(p => new ArchiveEntryInfo(p, 0, true)).ToList();

        public byte[] ReadEntryBytes(string virtualPath) => _reader.ReadFileBytes(virtualPath);

        public void Dispose() => _reader.Dispose();
    }
}
