using System.Text.Json;
using LaptopReinstallKit.Core.Abstractions;

namespace LaptopReinstallKit.Core.Services;

public sealed class JsonFileBackupStore : IBackupStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _backupsRoot;

    public JsonFileBackupStore(string backupsRoot)
    {
        _backupsRoot = backupsRoot;
    }

    public async Task SaveRunBackupAsync(RunBackupManifest manifest, CancellationToken cancellationToken = default)
    {
        var runDir = Path.Combine(_backupsRoot, manifest.RunId);
        Directory.CreateDirectory(runDir);

        var filePath = Path.Combine(runDir, "manifest.json");
        await using var stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, manifest, SerializerOptions, cancellationToken);
    }

    public async Task<RunBackupManifest?> LoadRunBackupAsync(string runId, CancellationToken cancellationToken = default)
    {
        var filePath = Path.Combine(_backupsRoot, runId, "manifest.json");
        if (!File.Exists(filePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<RunBackupManifest>(stream, SerializerOptions, cancellationToken);
    }

    public async Task<IReadOnlyList<RunBackupSummary>> ListRunsAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_backupsRoot))
        {
            return [];
        }

        var summaries = new List<RunBackupSummary>();
        foreach (var dir in Directory.GetDirectories(_backupsRoot))
        {
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            await using var stream = File.OpenRead(manifestPath);
            var manifest = await JsonSerializer.DeserializeAsync<RunBackupManifest>(stream, SerializerOptions, cancellationToken);
            if (manifest is not null)
            {
                summaries.Add(new RunBackupSummary(
                    manifest.RunId,
                    manifest.CreatedAtUtc,
                    manifest.ProfileName,
                    manifest.Snapshots.Count));
            }
        }

        return summaries.OrderByDescending(s => s.CreatedAtUtc).ToList();
    }
}
