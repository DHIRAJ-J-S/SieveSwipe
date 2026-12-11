using System.Diagnostics;
using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services.Parsers;

public static class ExecutableParser
{
    public static ExecutableMetadata Parse(string filePath)
    {
        string architecture = "Unknown";
        bool isDotNet = false;

        try
        {
            var ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext is ".exe" or ".dll")
            {
                (architecture, isDotNet) = ReadPeArchitecture(filePath);
            }
            else if (ext == ".msi")
            {
                architecture = "Windows Installer Package";
            }
        }
        catch
        {
            // Best-effort metadata inspection
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(filePath);
            return new ExecutableMetadata
            {
                Architecture = architecture,
                ProductName = NullIfEmpty(info.ProductName),
                FileDescription = NullIfEmpty(info.FileDescription),
                FileVersion = NullIfEmpty(info.FileVersion),
                ProductVersion = NullIfEmpty(info.ProductVersion),
                CompanyName = NullIfEmpty(info.CompanyName),
                Copyright = NullIfEmpty(info.LegalCopyright),
                IsDotNetAssembly = isDotNet
            };
        }
        catch
        {
            return new ExecutableMetadata { Architecture = architecture, IsDotNetAssembly = isDotNet };
        }
    }

    private static (string Architecture, bool IsDotNet) ReadPeArchitecture(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs);

        if (fs.Length < 64)
            return ("Unknown", false);

        if (br.ReadUInt16() != 0x5A4D) // "MZ"
            return ("Unknown", false);

        fs.Position = 0x3C;
        int peOffset = br.ReadInt32();
        if (peOffset <= 0 || peOffset + 24 > fs.Length)
            return ("Unknown", false);

        fs.Position = peOffset;
        if (br.ReadUInt32() != 0x00004550) // "PE\0\0"
            return ("Unknown", false);

        ushort machine = br.ReadUInt16();
        // Skip NumberOfSections (2), TimeDateStamp (4), PointerToSymbolTable (4), NumberOfSymbols (4)
        fs.Position += 14;
        ushort sizeOfOptionalHeader = br.ReadUInt16();
        fs.Position += 2; // Characteristics

        bool isDotNet = false;
        if (sizeOfOptionalHeader >= 208 && fs.Position + sizeOfOptionalHeader <= fs.Length)
        {
            long optStart = fs.Position;
            ushort magic = br.ReadUInt16();
            // DataDirectory[14] (COM Descriptor / CLR Runtime Header)
            int clrDirOffset = magic switch
            {
                0x010B => 208, // PE32
                0x020B => 224, // PE32+
                _ => -1
            };

            if (clrDirOffset > 0 && optStart + clrDirOffset + 8 <= fs.Length)
            {
                fs.Position = optStart + clrDirOffset;
                uint clrRva = br.ReadUInt32();
                uint clrSize = br.ReadUInt32();
                isDotNet = clrRva != 0 && clrSize != 0;
            }
        }

        var archLabel = machine switch
        {
            0x8664 => "x64 (64-bit)",
            0x014C => isDotNet ? "x86 / AnyCPU (.NET)" : "x86 (32-bit)",
            0xAA64 => "ARM64",
            0x01C4 => "ARM (Thumb-2)",
            _ => $"Machine 0x{machine:X4}"
        };

        return (archLabel, isDotNet);
    }

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
