using SieveSwipe.Core.Models;

namespace SieveSwipe.Core.Services;

public static class FileCategoryClassifier
{
    private static readonly Dictionary<string, (FileCategory Category, string Label)> ExtensionMap =
        new(StringComparer.OrdinalIgnoreCase)
        {

            [".jpg"] = (FileCategory.Image, "JPEG Image"),
            [".jpeg"] = (FileCategory.Image, "JPEG Image"),
            [".png"] = (FileCategory.Image, "PNG Image"),
            [".webp"] = (FileCategory.Image, "WebP Image"),
            [".gif"] = (FileCategory.Image, "GIF Image"),
            [".bmp"] = (FileCategory.Image, "Bitmap Image"),
            [".ico"] = (FileCategory.Image, "Icon"),
            [".tif"] = (FileCategory.Image, "TIFF Image"),
            [".tiff"] = (FileCategory.Image, "TIFF Image"),

            [".svg"] = (FileCategory.Svg, "SVG Vector Graphic"),
            [".heic"] = (FileCategory.RawOrModernImage, "HEIC Image"),
            [".heif"] = (FileCategory.RawOrModernImage, "HEIF Image"),
            [".avif"] = (FileCategory.RawOrModernImage, "AVIF Image"),
            [".raw"] = (FileCategory.RawOrModernImage, "RAW Camera Image"),
            [".cr2"] = (FileCategory.RawOrModernImage, "Canon RAW Image"),
            [".cr3"] = (FileCategory.RawOrModernImage, "Canon RAW Image"),
            [".nef"] = (FileCategory.RawOrModernImage, "Nikon RAW Image"),
            [".dng"] = (FileCategory.RawOrModernImage, "Digital Negative RAW"),
            [".arw"] = (FileCategory.RawOrModernImage, "Sony RAW Image"),
            [".orf"] = (FileCategory.RawOrModernImage, "Olympus RAW Image"),
            [".rw2"] = (FileCategory.RawOrModernImage, "Panasonic RAW Image"),

            [".mp4"] = (FileCategory.Video, "MP4 Video"),
            [".mkv"] = (FileCategory.Video, "MKV Video"),
            [".mov"] = (FileCategory.Video, "QuickTime Video"),
            [".avi"] = (FileCategory.Video, "AVI Video"),
            [".wmv"] = (FileCategory.Video, "WMV Video"),
            [".webm"] = (FileCategory.Video, "WebM Video"),
            [".m4v"] = (FileCategory.Video, "M4V Video"),

            [".mp3"] = (FileCategory.Audio, "MP3 Audio"),
            [".wav"] = (FileCategory.Audio, "WAV Audio"),
            [".flac"] = (FileCategory.Audio, "FLAC Audio"),
            [".m4a"] = (FileCategory.Audio, "M4A Audio"),
            [".aac"] = (FileCategory.Audio, "AAC Audio"),
            [".ogg"] = (FileCategory.Audio, "OGG Audio"),
            [".wma"] = (FileCategory.Audio, "WMA Audio"),

            [".pdf"] = (FileCategory.Pdf, "PDF Document"),

            [".md"] = (FileCategory.Markdown, "Markdown Document"),
            [".markdown"] = (FileCategory.Markdown, "Markdown Document"),
            [".rtf"] = (FileCategory.Rtf, "Rich Text Document"),
            [".epub"] = (FileCategory.Epub, "EPUB E-Book"),

            [".html"] = (FileCategory.MarkupConfig, "HTML Document"),
            [".htm"] = (FileCategory.MarkupConfig, "HTML Document"),
            [".xml"] = (FileCategory.MarkupConfig, "XML Document"),
            [".xaml"] = (FileCategory.MarkupConfig, "XAML Markup"),
            [".yaml"] = (FileCategory.MarkupConfig, "YAML Config"),
            [".yml"] = (FileCategory.MarkupConfig, "YAML Config"),
            [".toml"] = (FileCategory.MarkupConfig, "TOML Config"),
            [".ini"] = (FileCategory.MarkupConfig, "INI Config"),
            [".cfg"] = (FileCategory.MarkupConfig, "Config File"),
            [".conf"] = (FileCategory.MarkupConfig, "Config File"),
            [".json"] = (FileCategory.MarkupConfig, "JSON Data"),
            [".jsonc"] = (FileCategory.MarkupConfig, "JSON with Comments"),
            [".csproj"] = (FileCategory.MarkupConfig, "C# Project"),
            [".props"] = (FileCategory.MarkupConfig, "MSBuild Props"),
            [".targets"] = (FileCategory.MarkupConfig, "MSBuild Targets"),
            [".manifest"] = (FileCategory.MarkupConfig, "Application Manifest"),
            [".plist"] = (FileCategory.MarkupConfig, "Property List"),

            [".txt"] = (FileCategory.TextCode, "Text File"),
            [".csv"] = (FileCategory.TextCode, "CSV Table"),
            [".tsv"] = (FileCategory.TextCode, "TSV Table"),
            [".log"] = (FileCategory.TextCode, "Log File"),
            [".srt"] = (FileCategory.TextCode, "SRT Subtitles"),
            [".vtt"] = (FileCategory.TextCode, "WebVTT Subtitles"),
            [".ass"] = (FileCategory.TextCode, "ASS Subtitles"),
            [".cs"] = (FileCategory.TextCode, "C# Source"),
            [".py"] = (FileCategory.TextCode, "Python Script"),
            [".js"] = (FileCategory.TextCode, "JavaScript"),
            [".mjs"] = (FileCategory.TextCode, "JavaScript Module"),
            [".ts"] = (FileCategory.TextCode, "TypeScript"),
            [".tsx"] = (FileCategory.TextCode, "TypeScript JSX"),
            [".jsx"] = (FileCategory.TextCode, "JavaScript JSX"),
            [".cpp"] = (FileCategory.TextCode, "C++ Source"),
            [".cc"] = (FileCategory.TextCode, "C++ Source"),
            [".c"] = (FileCategory.TextCode, "C Source"),
            [".h"] = (FileCategory.TextCode, "C/C++ Header"),
            [".hpp"] = (FileCategory.TextCode, "C++ Header"),
            [".java"] = (FileCategory.TextCode, "Java Source"),
            [".kt"] = (FileCategory.TextCode, "Kotlin Source"),
            [".go"] = (FileCategory.TextCode, "Go Source"),
            [".rs"] = (FileCategory.TextCode, "Rust Source"),
            [".rb"] = (FileCategory.TextCode, "Ruby Script"),
            [".php"] = (FileCategory.TextCode, "PHP Script"),
            [".sh"] = (FileCategory.TextCode, "Shell Script"),
            [".ps1"] = (FileCategory.TextCode, "PowerShell Script"),
            [".bat"] = (FileCategory.TextCode, "Batch Script"),
            [".cmd"] = (FileCategory.TextCode, "Command Script"),
            [".sql"] = (FileCategory.TextCode, "SQL Script"),
            [".css"] = (FileCategory.TextCode, "CSS Stylesheet"),
            [".scss"] = (FileCategory.TextCode, "SCSS Stylesheet"),
            [".env"] = (FileCategory.TextCode, "Environment Config"),
            [".gitignore"] = (FileCategory.TextCode, "Git Ignore"),
            [".editorconfig"] = (FileCategory.TextCode, "EditorConfig"),

            [".docx"] = (FileCategory.OfficeDocument, "Word Document"),
            [".pptx"] = (FileCategory.OfficeDocument, "PowerPoint Presentation"),
            [".xlsx"] = (FileCategory.OfficeDocument, "Excel Workbook"),
            [".doc"] = (FileCategory.OfficeDocument, "Legacy Word Document"),
            [".ppt"] = (FileCategory.OfficeDocument, "Legacy PowerPoint"),
            [".xls"] = (FileCategory.OfficeDocument, "Legacy Excel Workbook"),

            [".zip"] = (FileCategory.Archive, "ZIP Archive"),
            [".7z"] = (FileCategory.Archive, "7-Zip Archive"),
            [".rar"] = (FileCategory.Archive, "RAR Archive"),
            [".tar"] = (FileCategory.Archive, "TAR Archive"),
            [".gz"] = (FileCategory.Archive, "GZip Archive"),
            [".tgz"] = (FileCategory.Archive, "TAR.GZ Archive"),
            [".bz2"] = (FileCategory.Archive, "BZip2 Archive"),
            [".xz"] = (FileCategory.Archive, "XZ Archive"),

            [".exe"] = (FileCategory.Executable, "Windows Executable"),
            [".msi"] = (FileCategory.Executable, "Windows Installer"),
            [".dll"] = (FileCategory.Executable, "Dynamic Link Library"),

            [".stl"] = (FileCategory.Mesh3D, "STL 3D Mesh"),
            [".obj"] = (FileCategory.Mesh3D, "OBJ 3D Model"),
            [".step"] = (FileCategory.CadStep, "STEP CAD Model"),
            [".stp"] = (FileCategory.CadStep, "STEP CAD Model"),
        };

    public static (FileCategory Category, string Label) Classify(string extension, string fileName = "")
    {
        if (!string.IsNullOrEmpty(extension) && ExtensionMap.TryGetValue(extension, out var match))
            return match;

        // Handle extensionless known text files such as README, LICENSE, Dockerfile, Makefile
        if (string.IsNullOrEmpty(extension) && !string.IsNullOrEmpty(fileName))
        {
            var upper = fileName.ToUpperInvariant();
            if (upper is "README" or "LICENSE" or "CHANGELOG" or "MAKEFILE" or "DOCKERFILE" or ".GITIGNORE" or ".ENV")
                return (FileCategory.TextCode, "Text / Config File");
        }

        var fallbackLabel = string.IsNullOrWhiteSpace(extension)
            ? "File"
            : $"{extension.TrimStart('.').ToUpperInvariant()} File";

        return (FileCategory.OtherFallback, fallbackLabel);
    }
}
