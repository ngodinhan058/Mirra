using System;
using System.Text.RegularExpressions;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Mirra;

internal sealed class ScriptColors : DocumentColorizingTransformer
{
    static readonly Regex Tokens = new("""
        //[^\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|`[^`]*`|\b(?:const|let|var|if|else|for|while|function|return|break|continue|true|false|null|type|interface|number|string|boolean)\b|\b\d+(?:\.\d+)?\b|\b[A-Za-z_$]\w*(?=\s*\()
        """,RegexOptions.None,System.TimeSpan.FromMilliseconds(40));

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length>4000) return;
        var text=CurrentContext.Document.GetText(line);
        try {
            foreach (Match m in Tokens.Matches(text)) {
                var brush=m.Value[0] switch {
                    '/' => Brushes.DarkSeaGreen,
                    '"' or '\'' or '`' => Brushes.PeachPuff,
                    >= '0' and <= '9' => Brushes.Aquamarine,
                    _ => m.Index+m.Length<text.Length && text.AsSpan(m.Index+m.Length).TrimStart().StartsWith("(")
                        ? Brushes.SkyBlue : Brushes.Plum
                };
                ChangeLinePart(line.Offset+m.Index,line.Offset+m.Index+m.Length,part=>part.TextRunProperties.SetForegroundBrush(brush));
            }
        } catch (RegexMatchTimeoutException) { /* keep the editor usable on long malformed lines */ }
    }
}
