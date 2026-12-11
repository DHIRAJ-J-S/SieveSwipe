using System.ComponentModel;
using System.Diagnostics;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Linux;

internal sealed record TrashResult(int Deleted, long Bytes, List<FileDeletionFailure> Failures, List<FileItem> NoTrash);

internal sealed class NoTrashException : IOException;

internal static class Trash
{
    /// <summary>Moves files to the desktop trash. A file that cannot be trashed is reported and left alone.</summary>
    public static Task<TrashResult> MoveAsync(
        IReadOnlyList<FileItem> files, IProgress<int> progress) => Task.Run(() =>
    {
        int deleted = 0;
        long bytes = 0;
        var failures = new List<FileDeletionFailure>();
        var noTrash = new List<FileItem>();
        for (int i = 0; i < files.Count; i++)
        {
            progress.Report(i);
            var file = files[i];
            try
            {
                MoveOne(file.FullPath);
                deleted++;
                bytes += file.SizeBytes;
            }
            catch (NoTrashException)
            {
                noTrash.Add(file);
            }
            catch (Exception ex)
            {
                failures.Add(new FileDeletionFailure(file.FullPath, file.FileName, ex.Message));
            }
        }
        return new TrashResult(deleted, bytes, failures, noTrash);
    });

    /// <summary>Permanently deletes the files that have no trash to go to, if the user agreed, or reports them as left alone.</summary>
    public static Task<TrashResult> FinishAsync(TrashResult result, bool deleteForGood) => Task.Run(() =>
    {
        int deleted = result.Deleted;
        long bytes = result.Bytes;
        var failures = result.Failures.ToList();
        foreach (var file in result.NoTrash)
        {
            try
            {
                if (!deleteForGood)
                    throw new IOException("Cancelled.");
                File.Delete(file.FullPath);
                deleted++;
                bytes += file.SizeBytes;
            }
            catch (Exception ex)
            {
                failures.Add(new FileDeletionFailure(file.FullPath, file.FileName, ex.Message));
            }
        }
        return new TrashResult(deleted, bytes, failures, []);
    });

    private static void MoveOne(string path)
    {
        if (!Path.Exists(path))
            throw new IOException("File no longer exists.");

        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo("gio", ["trash", "--", path])
            {
                RedirectStandardError = true,
                Environment = { ["LC_ALL"] = "C.UTF-8" } // the messages below are matched in English
            })!;
        }
        catch (Win32Exception)
        {
            throw new IOException("The \"gio\" command is missing. On Ubuntu, install libglib2.0-bin.");
        }

        using (process)
        {
            var error = process.StandardError.ReadToEnd().Trim();
            process.WaitForExit();
            if (process.ExitCode != 0 && Path.Exists(path) && (error.Contains("is not supported")
                || error.Contains("Unable to find or create trash directory") || error.Contains("across filesystem boundaries")))
                throw new NoTrashException();
            if (process.ExitCode != 0 || Path.Exists(path))
                throw new IOException(error.Length > 0 ? error : "The file was not moved to the trash.");
        }
    }
}
