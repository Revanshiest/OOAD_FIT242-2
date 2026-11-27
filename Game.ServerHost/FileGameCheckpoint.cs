using System.Text.Json;
using GameServer.Resharding;

internal sealed class FileGameCheckpoint(string fileName, ISnapshotCodec codec)
{
    private readonly string _fullPath = Path.GetFullPath(fileName);

    public IReadOnlyList<GameSnapshot> Load()
    {
        if (!File.Exists(_fullPath))
        {
            return [];
        }

        using var checkpoint = JsonDocument.Parse(File.ReadAllBytes(_fullPath));
        return checkpoint.RootElement.EnumerateArray().Select(entry => codec.Deserialize(entry.GetRawText())).ToArray();
    }

    public void Save(IReadOnlyList<GameSnapshot> snapshots)
    {
        var stagingPath = $"{_fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = File.Open(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartArray();
                foreach (var snapshot in snapshots)
                {
                    writer.WriteRawValue(codec.Serialize(snapshot));
                }

                writer.WriteEndArray();
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(stagingPath, _fullPath, overwrite: true);
        }
        finally
        {
            File.Delete(stagingPath);
        }
    }
}
