using System;
using System.Data;
using System.IO;
using Microsoft.Data.Sqlite;
using static Helpers;
using static Upatcher;

namespace UniversalPatcher
{
    /// <summary>
    /// Stock CVN database. Same members the engine used on the original Access file, but stored in
    /// SQLite (DB/cvn.sqlite, produced from DB/cvn.mdb by tools/ConvertDatabases) so it works everywhere.
    /// </summary>
    public class CvnDB
    {
        public DataTable stockCvn;
        public DataTable refCvn;

        private static string ConnectionString
        {
            get
            {
                return new SqliteConnectionStringBuilder
                {
                    DataSource = Path.Combine(HostServices.DataRoot, "DB", "cvn.sqlite"),
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false
                }.ToString();
            }
        }

        public void LoadDB()
        {
            try
            {
                using (SqliteConnection conn = new SqliteConnection(ConnectionString))
                {
                    conn.Open();
                    stockCvn = ReadTable(conn, "cvn", "id, pn, cvn, xmlfile, alternatexml, segmentnr, ver, referencecvn", "id", "segmentnr");
                    refCvn = ReadTable(conn, "referencecvn", "id, pn, cvn", "id");
                }
            }
            catch (Exception ex)
            {
                LoggerBold("Cannot load the stock CVN database: " + ex.Message);
            }
        }

        private static DataTable ReadTable(SqliteConnection conn, string table, string columns, params string[] intColumns)
        {
            DataTable result = new DataTable(table);
            foreach (string col in columns.Split(new[] { ", " }, StringSplitOptions.None))
                result.Columns.Add(col, Array.IndexOf(intColumns, col) >= 0 ? typeof(int) : typeof(string));
            using (SqliteCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT " + columns + " FROM " + table + " ORDER BY position";
                using (SqliteDataReader reader = cmd.ExecuteReader())
                {
                    result.BeginLoadData();
                    object[] values = new object[result.Columns.Count];
                    while (reader.Read())
                    {
                        reader.GetValues(values);
                        result.LoadDataRow(values, true);
                    }
                    result.EndLoadData();
                }
            }
            return result;
        }

        public void AddtoStock(CVN cvn)
        {
            try
            {
                DataRow row = stockCvn.NewRow();
                row["pn"] = cvn.PN;
                row["cvn"] = cvn.cvn;
                row["segmentnr"] = cvn.SegmentNr;
                row["ver"] = cvn.Ver;
                row["xmlfile"] = cvn.XmlFile;
                DataRow[] res = refCvn.Select("pn = '" + cvn.PN + "'");
                if (res.Length > 0)
                    row["referencecvn"] = res[0]["cvn"].ToString().TrimStart('0');

                using (SqliteConnection conn = new SqliteConnection(ConnectionString))
                using (SqliteCommand cmd = conn.CreateCommand())
                {
                    conn.Open();
                    cmd.CommandText = "INSERT INTO cvn (id, pn, cvn, xmlfile, segmentnr, ver, referencecvn) " +
                        "VALUES ((SELECT MAX(id) + 1 FROM cvn), $pn, $cvn, $xmlfile, $segmentnr, $ver, $referencecvn) RETURNING id";
                    foreach (string col in new[] { "pn", "cvn", "xmlfile", "segmentnr", "ver", "referencecvn" })
                        cmd.Parameters.AddWithValue("$" + col, row[col]);
                    row["id"] = Convert.ToInt32(cmd.ExecuteScalar());
                }
                stockCvn.Rows.Add(row);
                row.AcceptChanges();
            }
            catch (Exception ex)
            {
                LoggerBold("Cannot add to the stock CVN database: " + ex.Message);
            }
        }

        /// <summary>Stores the row's alternatexml value, which the engine fills in when a second XML matches.</summary>
        public void SaveAlternateXml(DataRow row)
        {
            using (SqliteConnection conn = new SqliteConnection(ConnectionString))
            using (SqliteCommand cmd = conn.CreateCommand())
            {
                conn.Open();
                cmd.CommandText = "UPDATE cvn SET alternatexml = $xml WHERE id = $id";
                cmd.Parameters.AddWithValue("$xml", row["alternatexml"]);
                cmd.Parameters.AddWithValue("$id", row["id"]);
                cmd.ExecuteNonQuery();
            }
            row.AcceptChanges();
        }

        public string GetStockCvn(string PN, string Ver, string SegNr)
        {
            DataRow[] res = stockCvn.Select("pn = '" + PN + "' AND ver = '" + Ver + "' AND segmentnr = " + SegNr);
            if (res.Length == 0)
                res = refCvn.Select("pn = '" + PN + "'");
            return res.Length > 0 ? res[0]["cvn"].ToString() : "";
        }
    }
}
