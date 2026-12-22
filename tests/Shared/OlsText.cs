using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OlsFormat;

//This file is also compiled as C# 7.3, which has no nullable annotations
#pragma warning disable 8600, 8601, 8602, 8603, 8604, 8618, 8625, 8632

namespace UniversalPatcher.Testing
{
    /// <summary>What the application read from an .ols file besides the images, as text. Used for the recording and for the comparison.</summary>
    public static class OlsText
    {
        public static List<string> Maps(OlsFile ols)
        {
            return ols.Maps.Select(m => Text(m.Name) + Text(m.Description) + Text(m.Label) + Text(m.Unit) +
                m.Type + " " + m.Columns + "x" + m.Rows + " at " + m.Address.ToString("X") + "-" + m.EndAddress.ToString("X") + Cells(m.DataType, m.ElementSize, m.BigEndian, m.Signed) +
                Number(m.Scale) + Number(m.Offset) + Number(m.Divider) + Number(m.Min) + Number(m.Max) + " " + m.Decimals +
                " x: " + AxisText(m.XAxis) + " y: " + AxisText(m.YAxis) +
                " texts: " + (m.Enums == null ? "" : string.Join(", ", m.Enums.Select(e => e.Key + "=" + e.Value).ToArray())) +
                " folders: " + string.Join(", ", ols.FolderNames(m).ToArray())).ToList();
        }

        private static string AxisText(OlsFile.Axis a)
        {
            return Text(a.Name) + Text(a.Unit) + a.Count + (a.HasAddress ? " at " + a.Address.ToString("X") : "") + Cells(a.DataType, a.ElementSize, a.BigEndian, a.Signed) +
                Number(a.Scale) + Number(a.Offset) + " " + a.Decimals + " source " + a.DataSource +
                " values: " + (a.Values == null ? "" : string.Join(", ", a.Values.Select(v => Number(v).Trim()).ToArray()));
        }

        private static string Text(string s) { return "'" + s + "' "; }
        private static string Number(double v) { return " " + v.ToString("R", CultureInfo.InvariantCulture); }
        private static string Cells(uint type, int size, bool bigEndian, bool signed)
        {
            return " type " + type + "/" + size + (bigEndian ? " BE" : " LE") + (signed ? " signed" : "");
        }
    }
}
