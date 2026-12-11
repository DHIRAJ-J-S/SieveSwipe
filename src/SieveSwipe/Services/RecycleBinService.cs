using System.ComponentModel;
using System.Runtime.InteropServices;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Services;

public sealed record RecycleBatchResult(
    int DeletedCount,
    long BytesReclaimed,
    IReadOnlyList<FileDeletionFailure> Failures);

public sealed class RecycleBinService
{
    public Task<RecycleBatchResult> MoveToRecycleBinAsync(
        IReadOnlyList<FileItem> files,
        IProgress<(int Completed, int Total, string CurrentName)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            int deleted = 0;
            long reclaimed = 0;
            var failures = new List<FileDeletionFailure>();
            int total = files.Count;

            for (int i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = files[i];
                progress?.Report((i, total, item.FileName));

                try
                {
                    if (!File.Exists(item.FullPath))
                    {
                        failures.Add(new FileDeletionFailure(item.FullPath, item.FileName, "File no longer exists."));
                        continue;
                    }

                    Recycle(item.FullPath);

                    deleted++;
                    reclaimed += item.SizeBytes;
                }
                catch (Exception ex)
                {
                    failures.Add(new FileDeletionFailure(item.FullPath, item.FileName, ex.Message));
                }
            }

            progress?.Report((total, total, string.Empty));
            return new RecycleBatchResult(deleted, reclaimed, failures);
        }, cancellationToken);
    }

    private static void Recycle(string path)
    {
        // WANTNUKEWARNING: where there is no Recycle Bin (USB sticks, network drives) Windows asks
        // before deleting permanently, instead of silently doing so.
        var op = new SHFILEOPSTRUCT
        {
            wFunc = 3, // FO_DELETE
            pFrom = path + "\0\0",
            fFlags = 0x0040 | 0x0010 | 0x0004 | 0x4000 // ALLOWUNDO | NOCONFIRMATION | SILENT | WANTNUKEWARNING
        };

        int error = SHFileOperationW(ref op);
        if (error == 0 && !op.fAnyOperationsAborted && !File.Exists(path))
            return;

        throw new IOException(op.fAnyOperationsAborted || error == 1223
            ? "Cancelled."
            : error == 0 ? "Windows did not delete the file." : new Win32Exception(error).Message);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT op);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        public string? lpszProgressTitle;
    }
}
