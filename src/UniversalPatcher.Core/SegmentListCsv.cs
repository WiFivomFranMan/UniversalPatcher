using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UniversalPatcher
{
    /// <summary>
    /// The segment list of many files as a .csv file, as the original's "Save CSV" and "Save CSV(dec)" write it.
    /// The original leaves out the last segment, and repeats the value to the left where a value is missing. This does neither.
    /// </summary>
    public static class SegmentListCsv
    {
        private static readonly PropertyInfo[] Columns = typeof(StaticSegmentInfo).GetProperties();

        public static void Write(string fileName, IEnumerable<StaticSegmentInfo> segments, bool asDecimal)
        {
            using (StreamWriter writer = new StreamWriter(fileName) { NewLine = "\r\n" })
            {
                writer.WriteLine(string.Join(";", Columns.Select(c => c.Name)));
                foreach (StaticSegmentInfo segment in segments)
                {
                    string row = string.Join(";", Columns.Select(c =>
                    {
                        string value = (string)c.GetValue(segment) ?? "";
                        return asDecimal ? Decimal(c.Name, value) : value;
                    }));
                    writer.WriteLine(row.Replace(",", " ").Replace("\r\n", ":").Replace("\n", ":"));
                }
            }
        }

        private static string Decimal(string column, string value)
        {
            if (column.Contains("Address"))
                return string.Join(":", value.Split(',').Select(Range));
            bool number = column.StartsWith("CS", StringComparison.Ordinal) || column.Contains("Size") || column == "cvn";
            return number && Helpers.HexToUint(value, out uint result) ? result.ToString() : value;
        }

        /// <summary>"8000 - BFFF" becomes "32768 - 49151".</summary>
        private static string Range(string block)
        {
            string[] ends = block.Split('-');
            return ends.Length > 1 && Helpers.HexToUint(ends[0], out uint start) && Helpers.HexToUint(ends[1], out uint end) ? start + " - " + end : "";
        }
    }
}
