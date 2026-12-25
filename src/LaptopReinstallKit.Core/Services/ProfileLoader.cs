using System.Text.Json;
using System.Text.Json.Serialization;
using LaptopReinstallKit.Core.Models;

namespace LaptopReinstallKit.Core.Services;

public static class ProfileLoader
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static async Task<SetupProfile> LoadFromFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Profile path cannot be empty.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Profile file not found: {filePath}", filePath);
        }

        await using var stream = File.OpenRead(filePath);
        var profile = await JsonSerializer.DeserializeAsync<SetupProfile>(stream, SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException($"Failed to deserialize profile: {filePath}");

        Validate(profile);
        return profile;
    }

    public static async Task SaveToFileAsync(SetupProfile profile, string filePath, CancellationToken cancellationToken = default)
    {
        Validate(profile);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, profile, SerializerOptions, cancellationToken);
    }

    public static void Validate(SetupProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            throw new InvalidDataException("Profile 'name' must not be empty.");
        }

        var duplicateSoftware = profile.Software
            .GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => string.IsNullOrWhiteSpace(g.Key) || g.Count() > 1);

        if (duplicateSoftware is not null)
        {
            throw new InvalidDataException($"Invalid or duplicate software id in profile: '{duplicateSoftware.Key}'.");
        }

        var duplicateTask = profile.Tasks
            .GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => string.IsNullOrWhiteSpace(g.Key) || g.Count() > 1);

        if (duplicateTask is not null)
        {
            throw new InvalidDataException($"Invalid or duplicate task id in profile: '{duplicateTask.Key}'.");
        }
    }
}
