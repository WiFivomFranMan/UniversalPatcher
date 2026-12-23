using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UniversalPatcher
{
    public enum RtfAlignment { Left, Center, Right, Justify }
    /// <param name="Size">In points.</param>
    public sealed record RtfRun(string Text, bool Bold, bool Italic, double Size);
    public sealed record RtfParagraph(RtfAlignment Alignment, IReadOnlyList<RtfRun> Runs)
    {
        public string Text => string.Concat(Runs.Select(r => r.Text));
    }

    /// <summary>Reads and writes simple RTF: text with bold parts, sizes and alignment. Colours, pictures and tables are not kept.</summary>
    public static class RtfText
    {
        // ---------------------------------------------------------------- writing

        /// <summary>The closing part of a document. RichEdit ends the last line with \par too, and does not show another line after it.</summary>
        public const string Footer = "\\par\r\n}\r\n";

        /// <summary>Everything before the first text. A file is this, any number of <see cref="Run"/>, and <see cref="Footer"/>.</summary>
        /// <param name="fontFamily">The name of one font. A program that does not have it uses another one.</param>
        /// <param name="size">In points.</param>
        public static string Header(string fontFamily, float size) =>
            // A semicolon ends the name of a font, and nothing can escape it.
            @"{\rtf1\ansi\ansicpg1252\deff0\nouicompat{\fonttbl{\f0\fnil\fcharset0 " + Escape(fontFamily.Replace(";", "")) + ";}}\r\n"
            + @"\viewkind4\uc1\pard\f0\fs" + Math.Max(1, (int)Math.Round(size * 2)) + " ";

        /// <summary>One piece of text, which does not have to be a whole line.</summary>
        public static string Run(string text, bool bold) => bold ? @"\b " + Escape(text) + @"\b0 " : Escape(text);

        public static string Write(IEnumerable<(string Text, bool Bold)> pieces, string fontFamily, float sizeInPoints)
        {
            var rtf = new StringBuilder(Header(fontFamily, sizeInPoints));
            foreach (var (text, bold) in pieces)
                rtf.Append(Run(text, bold));
            return rtf.Append(Footer).ToString();
        }

        private static string Escape(string text)
        {
            var rtf = new StringBuilder(text.Length + 16);
            foreach (char c in text.ReplaceLineEndings("\n"))
            {
                if (c is '\n' or '\v')
                    rtf.Append("\\par\r\n");
                else if (c == '\t')
                    rtf.Append(@"\tab ");
                else if (c is '\\' or '{' or '}')
                    rtf.Append('\\').Append(c);
                else if (c is >= ' ' and <= '~')
                    rtf.Append(c);
                else    // The number is a signed one. The question mark is for programs that do not know Unicode.
                    rtf.Append(@"\u").Append((short)c).Append('?');
            }
            return rtf.ToString();
        }

        // ---------------------------------------------------------------- reading

        /// <param name="rtf">The bytes of the file as characters, so read it as Latin-1.</param>
        /// <exception cref="InvalidDataException">This is not an RTF document, or it is damaged.</exception>
        public static List<RtfParagraph> Read(string rtf) => new Reader(rtf).Read();

        private sealed class Reader
        {
            /// <summary>Groups with something else than text of the document.</summary>
            private static readonly HashSet<string> NotText = new HashSet<string>
            {
                "fonttbl", "colortbl", "stylesheet", "info", "pict", "nonshppict", "generator", "listtable", "listoverridetable", "filetbl", "revtbl", "rsidtbl",
                "header", "headerf", "headerl", "headerr", "footer", "footerf", "footerl", "footerr", "footnote", "xe", "tc", "objdata", "fldinst"
            };
            private static readonly Dictionary<string, string> Symbols = new Dictionary<string, string>
            {
                ["tab"] = "\t", ["cell"] = "\t", ["line"] = "\n", ["emdash"] = "\u2014", ["endash"] = "\u2013", ["bullet"] = "\u2022",
                ["lquote"] = "\u2018", ["rquote"] = "\u2019", ["ldblquote"] = "\u201C", ["rdblquote"] = "\u201D", ["emspace"] = "\u2003", ["enspace"] = "\u2002"
            };

            /// <summary>The code page of the languages a font can be marked for. The others use the one of the document.</summary>
            private static readonly Dictionary<int, int> CodePages = new Dictionary<int, int>
            {
                [128] = 932, [129] = 949, [134] = 936, [136] = 950, [161] = 1253, [162] = 1254, [163] = 1258, [177] = 1255, [178] = 1256, [186] = 1257, [204] = 1251, [222] = 874, [238] = 1250
            };

            private struct State
            {
                public bool Bold, Italic, Hidden;
                public int HalfPoints, Font;
                /// <summary>How many characters follow each \uN for programs that do not know Unicode.</summary>
                public int Fallback;
                public RtfAlignment Alignment;
            }

            private readonly string rtf;
            private int at;
            private State now = new State { HalfPoints = 24, Fallback = 1 };
            private readonly Stack<State> groups = new Stack<State>();
            private int codePage = 1252;
            private readonly Dictionary<int, int> fontCodePages = new Dictionary<int, int>();
            /// <summary>Characters written as numbers. In some languages it takes two to make one letter.</summary>
            private readonly List<byte> bytes = new List<byte>();
            private int toSkip;
            private readonly StringBuilder text = new StringBuilder();
            private State textState;
            private List<RtfRun> runs = new List<RtfRun>();
            private readonly List<RtfParagraph> paragraphs = new List<RtfParagraph>();

            public Reader(string rtf) { this.rtf = rtf; }

            public List<RtfParagraph> Read()
            {
                if (!rtf.StartsWith(@"{\rtf", StringComparison.Ordinal))
                    throw new InvalidDataException("This is not an RTF document.");
                while (at < rtf.Length)
                {
                    char c = rtf[at++];
                    switch (c)
                    {
                        case '{':
                            EndBytes();
                            toSkip = 0;
                            groups.Push(now);
                            break;
                        case '}':
                            EndBytes();
                            toSkip = 0;
                            RtfAlignment last = now.Alignment;
                            now = groups.Pop();
                            if (groups.Count > 0)
                                break;
                            // What follows the last bracket is not part of the document.
                            now.Alignment = last;
                            EndRun();
                            if (runs.Count > 0)
                                EndParagraph();
                            return paragraphs;
                        case '\\':
                            Control();
                            break;
                        case '\r' or '\n' or '\0':
                            break;
                        case >= '\u0080' and <= '\u00FF':
                            AddByte((byte)c);
                            break;
                        default:
                            Add(c.ToString());
                            break;
                    }
                }
                throw TooShort();
            }

            private static InvalidDataException TooShort() => new InvalidDataException("The RTF document is damaged: its end is missing.");

            private static Encoding CodePage(int number) => (number > 0 ? CodePagesEncodingProvider.Instance.GetEncoding(number) : null)
                ?? (number == 65001 ? Encoding.UTF8 : CodePagesEncodingProvider.Instance.GetEncoding(1252));

            /// <summary>Reads what follows a backslash.</summary>
            private void Control()
            {
                if (at >= rtf.Length)
                    throw TooShort();
                char symbol = rtf[at];
                if (!char.IsAsciiLetter(symbol))
                {
                    at++;
                    Symbol(symbol);
                    return;
                }
                EndBytes();
                int start = at;
                while (at < rtf.Length && char.IsAsciiLetter(rtf[at]))
                    at++;
                string word = rtf.Substring(start, at - start);
                start = at;
                if (at + 1 < rtf.Length && rtf[at] == '-' && char.IsAsciiDigit(rtf[at + 1]))
                    at++;
                while (at < rtf.Length && char.IsAsciiDigit(rtf[at]))
                    at++;
                int? number = null;
                if (at > start)
                {
                    if (!int.TryParse(rtf.AsSpan(start, at - start), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out int value))
                        throw new InvalidDataException("The RTF document is damaged: the number after \\" + word + " is too large.");
                    number = value;
                }
                if (at < rtf.Length && rtf[at] == ' ')
                    at++;
                Word(word, number);
            }

            private void Symbol(char symbol)
            {
                if (symbol == '\'')
                {
                    if (at + 2 > rtf.Length)
                        throw TooShort();
                    if (!byte.TryParse(rtf.AsSpan(at, 2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out byte value))
                        throw new InvalidDataException("The RTF document is damaged: \\'" + rtf.Substring(at, 2) + " is not a character.");
                    at += 2;
                    AddByte(value);
                    return;
                }
                switch (symbol)
                {
                    case '\\' or '{' or '}': Add(symbol.ToString()); break;
                    case '~': Add("\u00A0"); break;
                    case '_': Add("\u2011"); break;
                    case '\t': Add("\t"); break;
                    case '\r' or '\n':
                        if (symbol == '\r' && at < rtf.Length && rtf[at] == '\n')
                            at++;
                        Word("par", null);
                        break;
                    case '*': now.Hidden = true; break;     // "Leave this group out if you do not know it."
                }
            }

            private void Word(string word, int? number)
            {
                if (word == "bin")      // Raw data, in which brackets mean nothing.
                {
                    if (number is < 0 || number > rtf.Length - at)
                        throw TooShort();
                    at += number ?? 0;
                }
                if (toSkip > 0)
                {
                    toSkip--;
                    return;
                }
                if (word == "f")
                    now.Font = number ?? 0;
                else if (word == "fcharset" && CodePages.TryGetValue(number ?? 0, out int page))
                    fontCodePages[now.Font] = page;     // Part of the list of fonts, after the font's number.
                if (now.Hidden)
                    return;
                bool on = number != 0;
                switch (word)
                {
                    case "par" or "row" or "sect" or "page":
                        EndBytes();
                        EndRun();
                        EndParagraph();
                        break;
                    case "pard": now.Alignment = RtfAlignment.Left; break;
                    case "ql": now.Alignment = RtfAlignment.Left; break;
                    case "qc": now.Alignment = RtfAlignment.Center; break;
                    case "qr": now.Alignment = RtfAlignment.Right; break;
                    case "qj": now.Alignment = RtfAlignment.Justify; break;
                    case "plain": (now.Bold, now.Italic, now.HalfPoints) = (false, false, 24); break;
                    case "b": now.Bold = on; break;
                    case "i": now.Italic = on; break;
                    case "fs": now.HalfPoints = Math.Clamp(number ?? 24, 2, 3276); break;
                    case "ansicpg": codePage = number ?? 1252; break;
                    case "uc": now.Fallback = Math.Max(0, number ?? 1); break;
                    case "u":
                        Add(((char)(ushort)(number ?? '?')).ToString());
                        toSkip = now.Fallback;
                        break;
                    default:
                        if (NotText.Contains(word))
                            now.Hidden = true;
                        else if (Symbols.TryGetValue(word, out string characters))
                            Add(characters);
                        break;
                }
            }

            private void AddByte(byte value)
            {
                if (toSkip > 0)
                    toSkip--;
                else if (!now.Hidden)
                    bytes.Add(value);
            }

            private void EndBytes()
            {
                if (bytes.Count == 0)
                    return;
                string characters = CodePage(fontCodePages.GetValueOrDefault(now.Font, codePage)).GetString(bytes.ToArray());
                bytes.Clear();
                Add(characters);
            }

            private void Add(string characters)
            {
                EndBytes();
                if (now.Hidden)
                    return;
                if (toSkip > 0)
                {
                    toSkip--;
                    return;
                }
                if ((textState.Bold, textState.Italic, textState.HalfPoints) != (now.Bold, now.Italic, now.HalfPoints))
                    EndRun();
                textState = now;
                text.Append(characters);
            }

            private void EndRun()
            {
                if (text.Length > 0)
                    runs.Add(new RtfRun(text.ToString(), textState.Bold, textState.Italic, textState.HalfPoints / 2.0));
                text.Clear();
            }

            private void EndParagraph()
            {
                paragraphs.Add(new RtfParagraph(now.Alignment, runs));
                runs = new List<RtfRun>();
            }
        }
    }
}
