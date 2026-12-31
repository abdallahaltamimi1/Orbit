using System.Text;
using System.Text.RegularExpressions;
using Orbit.Ai.Text;
using UglyToad.PdfPig.Content;

namespace Orbit.Web.Documents;

/// <summary>
/// Builds the lines of one PDF page of a CV from the positions of its letters. The extractor for textbooks is not used here, because a CV needs what a book
/// does not: lines that hold only a year, a side column that is read on its own, and the indent that shows a list. A letter's position is always the
/// displayed (visual) order, so an Arabic line is turned into reading order whatever program made the file.
/// </summary>
internal static partial class CvPage
{
    /// <summary>A run of text on one line. A wide gap starts a new one.</summary>
    private sealed record Piece(double Left, double Right, string Text);
    private const double Indent = 12;

    [GeneratedRegex(@"[\u064B-\u065F\u0670\u0640]")] private static partial Regex Marks();
    [GeneratedRegex(@"^(?=.{4,32}$).*(?<!\d)(?:19|20)\d\d(?!\d)")] private static partial Regex OnlyDate();
    // A Latin word, a number, an address: it is written from left to right inside an Arabic line too.
    [GeneratedRegex(@"[A-Za-z\p{Nd}](?:[A-Za-z\p{Nd}@._%+/:'-]*[A-Za-z\p{Nd}+])?")] private static partial Regex LeftToRight();
    [GeneratedRegex(@"^\s*[•●▪■◦○►➢✓✔❖·\uE000-\uF8FF]")] private static partial Regex Bullet();

    public static string Read(Page page)
    {
        var lines = Lines(page);
        var arabic = ArabicText.ArabicRatio(string.Concat(lines.SelectMany(line => line).Select(piece => piece.Text))) > 0.5;
        if (Columns(lines) is not { } split) return Write(lines, arabic);
        // The part above the columns, then each column from top to bottom, then the part below.
        var left = split.Lines.Select(line => line.Where(piece => piece.Right <= split.Gutter).ToList()).ToList();
        var right = split.Lines.Select(line => line.Where(piece => piece.Right > split.Gutter).ToList()).ToList();
        return string.Join('\n', new[] { split.Above, arabic ? right : left, arabic ? left : right, split.Below }.Select(part => Write(part, arabic)).Where(part => part.Length > 0));
    }

    private static List<List<Piece>> Lines(Page page)
    {
        var rows = new List<List<Letter>>();
        foreach (var letter in page.Letters.Where(letter => !string.IsNullOrEmpty(letter.Value)).OrderByDescending(letter => letter.StartBaseLine.Y))
        {
            if (rows.Count > 0 && Math.Abs(rows[^1][0].StartBaseLine.Y - letter.StartBaseLine.Y) <= Math.Max(1.5, letter.PointSize * 0.15)) rows[^1].Add(letter);
            else rows.Add([letter]);
        }
        // A line with a single sign is a page number, or a vowel mark that the file draws on its own.
        return rows.Select(Pieces).Where(line => line.Sum(piece => piece.Text.Count(char.IsLetterOrDigit)) > 1 || line.Any(piece => Bullet().IsMatch(piece.Text))).ToList();
    }

    private static List<Piece> Pieces(List<Letter> row)
    {
        var pieces = new List<Piece>();
        var (text, left, right) = (new StringBuilder(), 0.0, 0.0);
        void Close()
        {
            var value = text.ToString().Trim();
            if (value.Length > 0) pieces.Add(new Piece(left, right, ArabicText.ContainsArabic(value) ? ReadingOrder(value) : value));
            text.Clear();
        }
        // Most files store their spaces. In them, a gap without a space is the border of a table cell. The other files show a space only as a gap.
        var (stored, space) = (row.Any(letter => string.IsNullOrWhiteSpace(letter.Value)), false);
        foreach (var letter in row.OrderBy(letter => letter.StartBaseLine.X))
        {
            if (string.IsNullOrWhiteSpace(letter.Value)) { space = true; continue; }
            var value = Plain(letter.Value);
            if (value.Length == 0) continue;
            var (start, end) = (Math.Min(letter.StartBaseLine.X, letter.EndBaseLine.X), Math.Max(letter.StartBaseLine.X, letter.EndBaseLine.X));
            if (text.Length > 0)
            {
                var gap = start - right;
                if (gap > Math.Max(14, letter.PointSize * 1.8) || stored && !space && gap > letter.PointSize * 0.3) Close();
                else if (space || !stored && gap > letter.PointSize * 0.16) text.Append(' ');
            }
            if (text.Length == 0) left = start;
            text.Append(value);
            (right, space) = (end, false);
        }
        Close();
        return pieces;
    }

    /// <summary>
    /// Turns an Arabic line from display order into reading order: the words change places and each word is turned round, but Latin words and numbers keep
    /// their letters. Several Latin words together ("Microsoft Excel") also keep their order.
    /// </summary>
    private static string ReadingOrder(string line)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Reverse().ToList();
        for (var from = 0; from < words.Count; from++)
        {
            var to = from;
            while (to < words.Count && !ArabicText.ContainsArabic(words[to])) to++;
            if (to - from > 1 && words[from..to].Any(word => word.Any(char.IsAsciiLetter))) words.Reverse(from, to - from);
            from = to;
        }
        var text = string.Join(' ', words.Select(word => LeftToRight().Replace(string.Concat(word.Reverse()), run => string.Concat(run.Value.Reverse()))));
        // Some programs store a bracket as it looks and others as it is meant. The first one always opens.
        return text.IndexOf(')') is var close and >= 0 && (text.IndexOf('(') is var open && (open < 0 || close < open)) ? string.Concat(text.Select(c => c == '(' ? ')' : c == ')' ? '(' : c)) : text;
    }

    /// <summary>One form for each letter. Joined letters ("ﻻ") are stored in reading order inside a line in display order, so they are turned round first.</summary>
    private static string Plain(string value)
    {
        var plain = Marks().Replace(value.Normalize(NormalizationForm.FormKC), "").Replace('ی', 'ي').Replace('ک', 'ك').Replace('ھ', 'ه').Trim();
        return plain.Length > 1 && ArabicText.ContainsArabic(plain) ? string.Concat(plain.Reverse()) : plain;
    }

    /// <summary>
    /// A side column: an empty strip from top to bottom with text on both sides. Dates at the edge of the page are not a column, and neither is a table,
    /// where almost every line has text on both sides.
    /// </summary>
    private static (double Gutter, List<List<Piece>> Above, List<List<Piece>> Lines, List<List<Piece>> Below)? Columns(List<List<Piece>> lines)
    {
        if (lines.Count == 0) return null;
        (int Score, double Gutter, int From, int To) best = default;
        var (start, end) = (lines.Min(line => line[0].Left), lines.Max(line => line[^1].Right));
        for (var x = start + (end - start) * 0.22; x <= start + (end - start) * 0.78; x += 4)
            for (var from = 0; from < lines.Count; from++)
            {
                var to = from;
                while (to < lines.Count && !lines[to].Any(piece => piece.Left < x && piece.Right > x)) to++;
                if (to == from) continue;
                var run = lines[from..to];
                var left = run.Count(line => line.Any(piece => piece.Right <= x && IsText(piece.Text)));
                var right = run.Count(line => line.Any(piece => piece.Left >= x && IsText(piece.Text)));
                var both = run.Count(line => line.Any(piece => piece.Right <= x) && line.Any(piece => piece.Left >= x));
                var score = Math.Min(left, right);
                if (score >= 4 && both < run.Count * 0.8 && score > best.Score) best = (score, x, from, to);
                from = to;
            }
        return best.Score == 0 ? null : (best.Gutter, lines[..best.From], lines[best.From..best.To], lines[best.To..]);
    }

    private static bool IsText(string text) => text.Count(char.IsLetterOrDigit) > 1 && !OnlyDate().IsMatch(text);

    private static string Write(List<List<Piece>> lines, bool arabic)
    {
        lines = lines.Where(line => line.Count > 0).ToList();
        if (lines.Count == 0) return "";
        // Some programs draw the dot of a list as a picture. Then only the indent shows that a line belongs to a list.
        var drawn = !lines.Any(line => Bullet().IsMatch((arabic ? line[^1] : line[0]).Text));
        var edge = arabic ? lines.Max(line => line[^1].Right) : lines.Min(line => line[0].Left);
        return string.Join('\n', lines.Select(line =>
        {
            var inside = arabic ? edge - line[^1].Right : line[0].Left - edge;
            var text = string.Join(" | ", (arabic ? Enumerable.Reverse(line) : line).Select(piece => piece.Text));
            return drawn && inside >= Indent ? "• " + text : text;
        }));
    }
}
