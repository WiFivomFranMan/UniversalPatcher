using System.Text;
using Xunit;

namespace UniversalPatcher.Tests;

/// <summary>
/// The RTF of saved logs and of the credits. What a RichTextBox of Windows Forms makes of the written text, and of Credits.rtf,
/// was compared by hand: it is the same.
/// </summary>
public sealed class RtfTextTests
{
    private static string Joined(IEnumerable<RtfParagraph> read) => string.Join("\n", read.Select(p => p.Text));
    /// <summary>The runs of all lines, with "\n" between the lines.</summary>
    private static List<(string, bool)> Pieces(IEnumerable<RtfParagraph> read) =>
        read.SelectMany((p, i) => p.Runs.Select(r => (r.Text, r.Bold)).Prepend(("\n", false)).Skip(i == 0 ? 1 : 0)).ToList();
    private static List<RtfParagraph> Body(string body) => RtfText.Read(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0 Arial;}{\f1\fcharset238 Arial CE;}{\f2\fcharset128 MS Mincho;}}" + body + "}");

    [Fact]
    public void Log_written_in_pieces_comes_back_the_same()
    {
        string file = RtfText.Header("Consolas", 9) + RtfText.Run("a", false) + RtfText.Run("b", true) + RtfText.Run("\r\n", false)
            + RtfText.Run("12", true) + RtfText.Run("34", false) + RtfText.Run(" x ", true) + RtfText.Run(" y ", false) + RtfText.Footer;
        var read = RtfText.Read(file);
        Assert.Equal([("a", false), ("b", true), ("\n", false), ("12", true), ("34", false), (" x ", true), (" y ", false)], Pieces(read));
        Assert.All(read.SelectMany(p => p.Runs), r => Assert.Equal((9.0, false), (r.Size, r.Italic)));
        // Writing all at once gives the same file.
        Assert.Equal(file, RtfText.Write([("a", false), ("b", true), ("\r\n", false), ("12", true), ("34", false), (" x ", true), (" y ", false)], "Consolas", 9));
    }

    [Theory]
    [InlineData(@"C:\new\par\b {x} \{ \'e4 }")]
    [InlineData(@"\b0 bold\")]
    [InlineData("tab\there\t")]
    [InlineData("ÄÖ é ñ č ł Привет 中文 ελ € – “x”…")]
    [InlineData("🔧 and 👩‍🔧")]
    [InlineData("")]
    [InlineData("\u0001 \u007F \u0080 \u00FF \uFFFD")]
    public void Any_text_comes_back_the_same(string text)
    {
        foreach (bool bold in new[] { false, true })
        {
            string file = RtfText.Write([("0", false), (text, bold), ("1", false)], "Consolas", 10.5f);
            Assert.All(file, c => Assert.InRange(c, '\n', '~'));
            var line = Assert.Single(RtfText.Read(file));
            Assert.Equal("0" + text + "1", line.Text);
            Assert.All(line.Runs, r => Assert.Equal(10.5, r.Size));
            Assert.Equal(bold ? text : "", string.Concat(line.Runs.Where(r => r.Bold).Select(r => r.Text)));
        }
    }

    [Fact]
    public void Every_kind_of_line_break_starts_a_line_and_the_file_has_Windows_ones()
    {
        string file = RtfText.Write([("\r\none\r\n\r\n", false), ("two\nthree\rfour\n\n", true), ("five\u2028six\u0085seven\feight\vnine\r\n", false)], "Consolas", 9);
        Assert.Equal("\none\n\ntwo\nthree\nfour\n\nfive\nsix\nseven\neight\nnine\n", Joined(RtfText.Read(file)));
        Assert.DoesNotContain('\n', file.Replace("\r\n", ""));
        Assert.DoesNotContain('\r', file.Replace("\r\n", ""));
        Assert.Contains("one\\par\r\n\\par\r\n", file);
        Assert.EndsWith("}\r\n", file);
    }

    [Fact]
    public void Header_names_the_font_and_its_size_in_half_points()
    {
        Assert.StartsWith(@"{\rtf1\ansi", RtfText.Header("Consolas", 9));
        Assert.Contains(@"{\f0\fnil\fcharset0 Consolas;}", RtfText.Header("Consolas", 9));
        Assert.EndsWith(@"\f0\fs18 ", RtfText.Header("Consolas", 9));
        Assert.EndsWith(@"\f0\fs17 ", RtfText.Header("Consolas", 8.5f));
        // Numbers in RTF are signed and have 16 bits.
        Assert.Equal(@"\u-4?\u8364?\u-10179?\u-8973?", RtfText.Run("\uFFFC€\U0001F4F3", false));
        // A name with characters that mean something in RTF does not damage the file.
        Assert.Equal("text", Joined(RtfText.Read(RtfText.Write([("text", false)], @"Odd; {font}\é", 9))));
    }

    [Fact]
    public void Long_log_comes_back_the_same()
    {
        var pieces = Enumerable.Range(0, 5000).SelectMany(i => new[] { ($"Line {i}: C:\\bins\\{{{i}}}\té", false), (" [Fixed]", true), ("\r\n", false) }).ToList();
        var read = RtfText.Read(RtfText.Write(pieces, "Consolas", 9));
        Assert.Equal(5001, read.Count);
        Assert.Equal(string.Concat(pieces.Select(p => p.Item1)).Replace("\r\n", "\n"), Joined(read));
        Assert.All(read.Take(5000), p => Assert.Equal([false, true], p.Runs.Select(r => r.Bold)));
    }

    // ---------------------------------------------------------------- reading files of other programs

    /// <summary>The same list as a RichTextBox gives for this file.</summary>
    [Fact]
    public void Credits_are_read_with_their_formatting()
    {
        var read = RtfText.Read(File.ReadAllText(Path.Combine(Repo.Root, "Credits.rtf"), Encoding.Latin1));
        Assert.Equal(
        [
            "Center|B24:Thanks", "Center|", "Left|B11:joukoy", "Left|11:Trying to create program with limited skills and learning by doing", "Left|B11:kur4o",
            "Left|11:Original idea for program and most tehcnical details come from kur4o", "Left|B11:Jonathan Valdez",
            "Left|11:First version of VPW Analyzer in UniversalPatcher was copy of Jonathan's VPW Analyzer", "Left|B11:Antus & NSFW",
            "Left|11:Lot of code copied from PCM Hammer/PCMlogger. Inlcuding hardware specific code in logger.", "Left|11:PCM hammer software  also included in program package",
            "Left|B11:kirnbas", "Left|11:Creator of MathparserTK library, included in app", "Left|B11:Michael Kelly", "Left|11:Creator of J2534DotNet library, included in app",
            "Left|B11:pcmhacking.net", "Left|11:Lot of help from several people in forum", "Left|",
            "Left|11:Thank you everybody for help and everyone who donated files and techical support during the process of creating the program.", "Left|"
        ], read.Select(p => p.Alignment + "|" + string.Join("|", p.Runs.Select(r => (r.Bold ? "B" : "") + (r.Italic ? "I" : "") + r.Size + ":" + r.Text))));
    }

    [Theory]
    [InlineData(@"\'e4\'80 \f1\'e8\'9a\f2\'93\'fa\'96\'7b", "ä€ čš日本")]
    [InlineData("\u00E4\u0080", "ä€")]
    [InlineData(@"a\u8212\'97b\uc2\u8364 xyc\uc0\u8364 d", "a—b€c€d")]
    [InlineData(@"\u-10179?\u-8407?\~\_\-", "\U0001F729\u00A0\u2011")]
    [InlineData(@"a\u8212\par b{\u8212}?", "a—b—?")]
    [InlineData(@"\lquote x\rquote\ldblquote y\rdblquote\endash\emdash\bullet\tab z\line w", "‘x’“y”–—•\tz\nw")]
    [InlineData("one\\\r\ntwo\\\nthree\r\nfour\\page five", "one\ntwo\nthreefour\nfive")]
    [InlineData(@"{\stylesheet{\s0 Normal;}}{\info{\title Secret}}{\*\unknown {\b x} y}{\pict\pngblip 89504e47}seen", "seen")]
    [InlineData(@"{\pict\bin7 }}}{{{\}after\bin3 {{{ all", "after all")]
    [InlineData(@"{\field{\*\fldinst HYPERLINK ""x""}{\fldrslt link}}\unknownword123 {\header top}", "link")]
    public void Text_of_other_programs_is_understood(string body, string text) => Assert.Equal(text, Joined(Body(body)));

    [Fact]
    public void Formatting_ends_with_its_group()
    {
        var read = Body(@"\fs20 a{\b\fs30 b{\i c}}d\b\i e\plain f\par\qr g{\pard\qj h\par}i\par\ql j\fs0 k");
        Assert.Equal(["a:10", "bB:15", "cBI:15", "d:10", "eBI:10", "f:12"], read[0].Runs.Select(r => r.Text + (r.Bold ? "B" : "") + (r.Italic ? "I" : "") + ":" + r.Size));
        Assert.Equal(["Left abcdef", "Justify gh", "Right i", "Left jk"], read.Select(p => p.Alignment + " " + string.Concat(p.Text)));
        // No size can be zero: a window could not show it.
        Assert.All(read.SelectMany(p => p.Runs), r => Assert.True(r.Size >= 1));
    }

    [Theory]
    [InlineData("", "not an RTF document")]
    [InlineData("Just text", "not an RTF document")]
    [InlineData(@"{\rtf1 text", "its end is missing")]
    [InlineData(@"{\rtf1 text\", "its end is missing")]
    [InlineData(@"{\rtf1 text\'e", "its end is missing")]
    [InlineData(@"{\rtf1 \bin99 x}", "its end is missing")]
    [InlineData(@"{\rtf1 \bin-1 x}", "its end is missing")]
    [InlineData(@"{\rtf1 \'zz}", @"\'zz is not a character")]
    [InlineData(@"{\rtf1 \fs99999999999 x}", @"the number after \fs is too large")]
    public void Damaged_files_are_refused_with_the_reason(string rtf, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => RtfText.Read(rtf)).Message);

    [Fact]
    public void Cut_off_and_garbled_files_never_do_anything_else()
    {
        string credits = File.ReadAllText(Path.Combine(Repo.Root, "Credits.rtf"), Encoding.Latin1);
        for (int length = 0; length <= credits.LastIndexOf('}'); length++)
            Assert.Throws<InvalidDataException>(() => RtfText.Read(credits[..length]));

        const string Likely = "{}\\'*u-019 bin\0é";
        var random = new Random(1);
        int read = 0;
        for (int i = 0; i < 5000; i++)
        {
            var garbled = new StringBuilder(credits);
            for (int changes = random.Next(1, 20); changes > 0; changes--)
                garbled[random.Next(6, garbled.Length)] = Likely[random.Next(Likely.Length)];
            try
            {
                RtfText.Read(garbled.ToString());
                read++;
            }
            catch (InvalidDataException) { }
        }
        Assert.InRange(read, 100, 4900);
    }
}
