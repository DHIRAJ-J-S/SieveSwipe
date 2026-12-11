using System.Text.RegularExpressions;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace SieveSwipe.Controls;

public static partial class RichTextPreviewRenderer
{
    public static void Render(
        RichTextBlock target,
        string content,
        string extension,
        bool isMarkdown,
        ElementTheme theme)
    {
        target.Blocks.Clear();
        bool dark = theme == ElementTheme.Dark ||
                    (theme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

        if (isMarkdown)
        {
            RenderMarkdown(target, content, dark);
        }
        else
        {
            RenderHighlightedCode(target, content, extension.ToLowerInvariant(), dark);
        }
    }

    private static void RenderMarkdown(RichTextBlock target, string content, bool dark)
    {
        var textBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 235, 238, 245) : Color.FromArgb(255, 28, 32, 40));
        var mutedBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 165, 175, 190) : Color.FromArgb(255, 95, 105, 120));
        var accentBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 110, 190, 255) : Color.FromArgb(255, 0, 95, 184));
        var codeBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 240, 180, 110) : Color.FromArgb(255, 155, 65, 10));

        bool inCodeBlock = false;
        using var sr = new StringReader(content);
        while (sr.ReadLine() is { } line)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inCodeBlock = !inCodeBlock;
                continue;
            }

            var p = new Paragraph { Margin = new Thickness(0, 2, 0, 4) };
            if (inCodeBlock)
            {
                p.FontFamily = new FontFamily("Cascadia Code, Consolas");
                p.FontSize = 12.5;
                p.Inlines.Add(new Run { Text = line, Foreground = codeBrush });
                target.Blocks.Add(p);
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                p.FontSize = 15;
                p.FontWeight = FontWeights.SemiBold;
                p.Margin = new Thickness(0, 8, 0, 3);
                p.Inlines.Add(new Run { Text = trimmed[4..], Foreground = accentBrush });
            }
            else if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                p.FontSize = 17;
                p.FontWeight = FontWeights.Bold;
                p.Margin = new Thickness(0, 10, 0, 4);
                p.Inlines.Add(new Run { Text = trimmed[3..], Foreground = accentBrush });
            }
            else if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                p.FontSize = 20;
                p.FontWeight = FontWeights.Bold;
                p.Margin = new Thickness(0, 4, 0, 6);
                p.Inlines.Add(new Run { Text = trimmed[2..], Foreground = accentBrush });
            }
            else if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                p.Margin = new Thickness(12, 2, 0, 4);
                p.Inlines.Add(new Run { Text = "▎ " + trimmed[2..], Foreground = mutedBrush, FontStyle = Windows.UI.Text.FontStyle.Italic });
            }
            else if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                AddInlineMarkdown(p, "• " + trimmed[2..], textBrush, codeBrush);
            }
            else
            {
                AddInlineMarkdown(p, line, textBrush, codeBrush);
            }

            target.Blocks.Add(p);
        }
    }

    private static void AddInlineMarkdown(Paragraph p, string text, Brush textBrush, Brush codeBrush)
    {
        var matches = InlineMarkdownRegex().Matches(text);
        int cursor = 0;
        foreach (Match m in matches)
        {
            if (m.Index > cursor)
                p.Inlines.Add(new Run { Text = text[cursor..m.Index], Foreground = textBrush });

            if (m.Groups["code"].Success)
            {
                p.Inlines.Add(new Run
                {
                    Text = m.Groups["code"].Value,
                    FontFamily = new FontFamily("Cascadia Code, Consolas"),
                    Foreground = codeBrush
                });
            }
            else if (m.Groups["bold"].Success)
            {
                p.Inlines.Add(new Run
                {
                    Text = m.Groups["bold"].Value,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = textBrush
                });
            }
            else if (m.Groups["italic"].Success)
            {
                p.Inlines.Add(new Run
                {
                    Text = m.Groups["italic"].Value,
                    FontStyle = Windows.UI.Text.FontStyle.Italic,
                    Foreground = textBrush
                });
            }

            cursor = m.Index + m.Length;
        }

        if (cursor < text.Length)
            p.Inlines.Add(new Run { Text = text[cursor..], Foreground = textBrush });
    }

    private static void RenderHighlightedCode(RichTextBlock target, string content, string ext, bool dark)
    {
        var defaultBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 224, 228, 236) : Color.FromArgb(255, 30, 34, 42));
        var commentBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 118, 155, 108) : Color.FromArgb(255, 0, 128, 0));
        var stringBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 214, 157, 133) : Color.FromArgb(255, 163, 21, 21));
        var keywordBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 86, 156, 214) : Color.FromArgb(255, 0, 0, 255));
        var keyBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 156, 220, 254) : Color.FromArgb(255, 4, 81, 165));
        var numberBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 181, 206, 168) : Color.FromArgb(255, 9, 134, 88));
        var lineNumBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 110, 118, 130) : Color.FromArgb(255, 145, 152, 165));

        var p = new Paragraph
        {
            FontFamily = new FontFamily("Cascadia Code, Consolas"),
            FontSize = 12.5,
            LineHeight = 19
        };

        int lineNo = 1;
        using var sr = new StringReader(content);
        while (sr.ReadLine() is { } line)
        {
            p.Inlines.Add(new Run { Text = $"{lineNo,3} │ ", Foreground = lineNumBrush });

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith("#", StringComparison.Ordinal) ||
                trimmed.StartsWith("--", StringComparison.Ordinal) ||
                (ext is ".ini" or ".toml" && trimmed.StartsWith(";", StringComparison.Ordinal)))
            {
                p.Inlines.Add(new Run { Text = line, Foreground = commentBrush });
            }
            else
            {
                TokenizeLine(p, line, ext, defaultBrush, stringBrush, keywordBrush, keyBrush, numberBrush);
            }

            p.Inlines.Add(new LineBreak());
            lineNo++;
        }

        target.Blocks.Add(p);
    }

    private static void TokenizeLine(
        Paragraph p,
        string line,
        string ext,
        Brush defaultBrush,
        Brush stringBrush,
        Brush keywordBrush,
        Brush keyBrush,
        Brush numberBrush)
    {
        var regex = ext is ".xml" or ".html" or ".htm" or ".xaml" or ".csproj" or ".props" or ".targets" or ".manifest"
            ? XmlTokenRegex()
            : CodeTokenRegex();

        int cursor = 0;
        foreach (Match m in regex.Matches(line))
        {
            if (m.Index > cursor)
                p.Inlines.Add(new Run { Text = line[cursor..m.Index], Foreground = defaultBrush });

            Brush brush = defaultBrush;
            if (m.Groups["str"].Success)
            {

                if (ext is ".json" or ".jsonc" &&
                    line.AsSpan(m.Index + m.Length).TrimStart().StartsWith(":"))
                {
                    brush = keyBrush;
                }
                else
                {
                    brush = stringBrush;
                }
            }
            else if (m.Groups["kw"].Success || m.Groups["tag"].Success)
            {
                brush = keywordBrush;
            }
            else if (m.Groups["attr"].Success)
            {
                brush = keyBrush;
            }
            else if (m.Groups["num"].Success)
            {
                brush = numberBrush;
            }

            p.Inlines.Add(new Run { Text = m.Value, Foreground = brush });
            cursor = m.Index + m.Length;
        }

        if (cursor < line.Length)
            p.Inlines.Add(new Run { Text = line[cursor..], Foreground = defaultBrush });
    }

    [GeneratedRegex(@"`(?<code>[^`]+)`|\*\*(?<bold>[^*]+)\*\*|\*(?<italic>[^*]+)\*")]
    private static partial Regex InlineMarkdownRegex();

    [GeneratedRegex(@"(?<str>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(?<kw>\b(?:public|private|protected|internal|class|record|struct|interface|enum|async|await|return|if|else|for|foreach|while|switch|case|using|namespace|import|from|def|function|const|let|var|true|false|null|None|True|False)\b)|(?<num>\b\d+(?:\.\d+)?\b)")]
    private static partial Regex CodeTokenRegex();

    [GeneratedRegex(@"(?<str>""[^""]*""|'[^']*')|(?<tag></?[A-Za-z0-9_.:-]+|/?>)|(?<attr>\b[A-Za-z0-9_.:-]+(?=\s*=))")]
    private static partial Regex XmlTokenRegex();
}
