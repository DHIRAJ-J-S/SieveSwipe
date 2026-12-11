using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;

namespace SieveSwipe.Linux;

/// <summary>Formatted Markdown and coloured source code, matching the Windows app's RichTextPreviewRenderer.</summary>
internal static partial class TextRenderer
{
    private static readonly FontFamily Mono = new("monospace");

    private static IBrush Pick(string light, string dark) =>
        Brush.Parse(Application.Current!.ActualThemeVariant == ThemeVariant.Dark ? dark : light);

    public static Control Markdown(string content)
    {
        var code = Pick("#9B410A", "#F0B46E");
        var panel = new StackPanel();
        bool inCode = false;
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            var text = line.TrimStart();
            if (text.StartsWith("```"))
            {
                inCode = !inCode;
                continue;
            }

            var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
            panel.Children.Add(block);
            int level = inCode ? 0 : text.TakeWhile(c => c == '#').Count();
            if (inCode)
            {
                block.Text = line;
                block.FontFamily = Mono;
                block.Foreground = code;
            }
            else if (level is >= 1 and <= 6 && text.Length > level && text[level] == ' ')
            {
                block.Text = text[(level + 1)..];
                block.FontSize = level switch { 1 => 24, 2 => 19, _ => 16 };
                block.FontWeight = FontWeight.Bold;
                block.Margin = new Thickness(0, 10, 0, 4);
            }
            else if (text.StartsWith("> "))
            {
                block.Text = text[2..];
                block.FontStyle = FontStyle.Italic;
                block.Opacity = 0.7;
                block.Margin = new Thickness(16, 2, 0, 4);
            }
            else if (text.StartsWith("- ") || text.StartsWith("* "))
                AddInline(block.Inlines!, "\u2022 " + text[2..], code);
            else
                AddInline(block.Inlines!, line, code);
        }
        return panel;
    }

    private static void AddInline(InlineCollection target, string text, IBrush code)
    {
        int cursor = 0;
        foreach (Match m in InlineMarkdown().Matches(text))
        {
            target.Add(new Run(text[cursor..m.Index]));
            target.Add(m.Groups["code"].Success ? new Run(m.Groups["code"].Value) { FontFamily = Mono, Foreground = code }
                : m.Groups["bold"].Success ? new Run(m.Groups["bold"].Value) { FontWeight = FontWeight.Bold }
                : new Run(m.Groups["italic"].Value) { FontStyle = FontStyle.Italic });
            cursor = m.Index + m.Length;
        }
        target.Add(new Run(text[cursor..]));
    }

    public static Control Code(string content, string extension)
    {
        extension = extension.ToLowerInvariant();
        IBrush comment = Pick("#008000", "#769B6C"), str = Pick("#A31515", "#D69D85"), keyword = Pick("#0000FF", "#569CD6"),
            key = Pick("#0451A5", "#9CDCFE"), number = Pick("#098658", "#B5CEA8"), lineNumber = Pick("#757B86", "#8A929E");
        var regex = extension is ".xml" or ".html" or ".htm" or ".xaml" or ".csproj" or ".props" or ".targets" or ".manifest"
            ? XmlToken() : CodeToken();

        var block = new TextBlock { FontFamily = Mono, FontSize = 13, LineHeight = 20 };
        var inlines = block.Inlines!;
        int n = 1;
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            inlines.Add(new Run($"{n++,4}  ") { Foreground = lineNumber });
            var text = line.TrimStart();
            if (text.StartsWith("//") || text.StartsWith('#') || text.StartsWith("--") || (extension is ".ini" or ".toml" && text.StartsWith(';')))
                inlines.Add(new Run(line) { Foreground = comment });
            else
            {
                int cursor = 0;
                foreach (Match m in regex.Matches(line))
                {
                    inlines.Add(new Run(line[cursor..m.Index]));
                    cursor = m.Index + m.Length;
                    bool jsonKey = extension is ".json" or ".jsonc" && line.AsSpan(cursor).TrimStart().StartsWith(":");
                    inlines.Add(new Run(m.Value)
                    {
                        Foreground = m.Groups["str"].Success ? (jsonKey ? key : str)
                            : m.Groups["kw"].Success || m.Groups["tag"].Success ? keyword
                            : m.Groups["attr"].Success ? key : number
                    });
                }
                inlines.Add(new Run(line[cursor..]));
            }
            inlines.Add(new LineBreak());
        }
        return block;
    }

    [GeneratedRegex(@"`(?<code>[^`]+)`|\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*]+)\*")]
    private static partial Regex InlineMarkdown();

    [GeneratedRegex(@"(?<str>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(?<kw>\b(?:public|private|protected|internal|class|record|struct|interface|enum|async|await|return|if|else|for|foreach|while|switch|case|using|namespace|import|from|def|function|const|let|var|true|false|null|None|True|False)\b)|(?<num>\b\d+(?:\.\d+)?\b)")]
    private static partial Regex CodeToken();

    [GeneratedRegex(@"(?<str>""[^""]*""|'[^']*')|(?<tag></?[A-Za-z0-9_.:-]+|/?>)|(?<attr>\b[A-Za-z0-9_.:-]+(?=\s*=))")]
    private static partial Regex XmlToken();
}
