using System.Text.Json;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public sealed record SavedDecision(string Path, SwipeDecision Decision, long SizeBytes, DateTimeOffset ModifiedAt, bool ComesBack = false);

public sealed record SavedSession(
    string Folder, bool IncludeSubfolders, DeckSortOrder SortOrder, DeckFilterKind FilterKind, List<SavedDecision> Decisions)
{
    public string Name => Path.GetFileName(Path.TrimEndingDirectorySeparator(Folder)) is { Length: > 0 } name ? name : Folder;
    public string Summary => Decisions.Count == 1 ? "1 file sorted" : $"{Decisions.Count} files sorted";
}

/// <summary>Unfinished sorting the user chose to keep for later: one entry per folder, newest first.</summary>
public sealed class SessionStore(string? file = null)
{
    private readonly string _file = file ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "SieveSwipe", "sessions.json");

    /// <summary>Everything saved, or nothing when the file can't be read.</summary>
    public IReadOnlyList<SavedSession> List()
    {
        try
        {
            return Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public SavedSession? Find(string folder) => List().FirstOrDefault(s => IsSame(s.Folder, folder));

    public void Save(DeckSessionController deck)
    {
        var sessions = Read();
        sessions.RemoveAll(s => IsSame(s.Folder, deck.RootFolderPath));
        sessions.Insert(0, new SavedSession(
            deck.RootFolderPath, deck.IncludeSubfolders, deck.SortOrder, deck.FilterKind, deck.GetDecisions()));
        Write(sessions);
        deck.HasUnsavedChanges = false;
    }

    public void Remove(string folder)
    {
        try
        {
            var sessions = Read();
            if (sessions.RemoveAll(s => IsSame(s.Folder, folder)) > 0)
                Write(sessions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The old entry stays listed; files that changed or are gone are skipped when it is opened.
        }
    }

    private List<SavedSession> Read()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<List<SavedSession>>(File.ReadAllText(_file)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Write(List<SavedSession> sessions)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        // Through a temporary file, so a crash can't leave half a file.
        File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(sessions));
        File.Move(_file + ".tmp", _file, overwrite: true);
    }

    private static bool IsSame(string a, string b) => string.Equals(
        Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
