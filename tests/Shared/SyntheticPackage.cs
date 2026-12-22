using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

//This file is also compiled as C# 7.3, which has no nullable annotations
#pragma warning disable 8600, 8601, 8602, 8603, 8604, 8618, 8625, 8632

namespace UniversalPatcher.Testing
{
    /// <summary>
    /// Packs synthetic images in the other file formats the application opens: .cal, .tun, .phz, .ols and .kp.
    ///
    /// Written from the format descriptions in the comments of the original source, without using its loaders or savers.
    /// For .ols the only description is the reader itself, so the field order here follows what it reads.
    /// Compressed data is stored in uncompressed deflate blocks and dates are fixed: the files must be the same bytes
    /// on every system and .NET version. The rules in SyntheticBin.cs apply here too.
    /// </summary>
    public static class SyntheticPackage
    {
        public const string Vin = "1GCHK23172F100001";

        /// <param name="images">The images to pack. All formats except .tun, .phz and .ols take one.</param>
        public static byte[] Pack(string packing, List<byte[]> images)
        {
            string[] p = packing.Split(':');
            switch (p[0])
            {
                case "none": return images[0];                      //Only the file name says that it is something else
                case "cal": return Cal(images[0], p[1]);
                case "tun": return Tun(images, true);
                case "tun-nometa": return Tun(images, false);
                case "phz": return Phz(images, false);
                case "phz-badhash": return Phz(images, true);
                case "ols-old": return OlsOldLayout(images);
                case "ols-segmented": return OlsSegmented(images);
                case "ols-empty": return OlsHeader(464).Finish();
                default: throw new ArgumentException(packing);
            }
        }

        //---------------------------------------------------------------- .cal: 1024 byte header + image without the boot or VIN block

        private static byte[] Cal(byte[] flash, string layout)
        {
            byte[] h = new byte[0x400];
            Encoding.ASCII.GetBytes(Vin).CopyTo(h, 0);
            Digits(h, 0x11, "0012589463");
            string[] partNumbers = { "0012593358", "0012208322", "0009354896" };
            h[0x1B] = (byte)partNumbers.Length;
            for (int i = 0; i < partNumbers.Length; i++)
                Digits(h, 0x1C + 10 * i, partNumbers[i]);
            for (int i = 0x80; i < h.Length; i++)
                h[i] = 0x20;
            Encoding.ASCII.GetBytes("Synthetic 12/22/26 " + layout).CopyTo(h, 0x80);

            Output o = new Output(0);
            o.Raw(h);
            if (layout == "vinblock")       //P01/P59 order: boot, OS above 1FFFF, calibration. 4000-7FFF is left out
            {
                o.Raw(flash, 0, 0x4000);
                o.Raw(flash, 0x20000, flash.Length - 0x20000);
                o.Raw(flash, 0x8000, 0x18000);
            }
            else
            {
                int first = int.Parse(layout, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                o.Raw(flash, first, flash.Length - first);
            }
            return o.ToArray();
        }

        private static void Digits(byte[] h, int at, string digits)
        {
            for (int i = 0; i < digits.Length; i++)
                h[at + i] = (byte)(digits[i] - '0');
        }

        //---------------------------------------------------------------- .tun: zlib stream of text + scrambled images

        private static byte[] Tun(List<byte[]> images, bool metadataEnd)
        {
            Output o = new Output(0);
            o.Raw(Encoding.ASCII.GetBytes("[FILE],2\r\nVERSION=7.1\r\nDECSEP=.\r\n" +
                "[INFO],4\r\nX=0A1B2C3D\r\nVIN=" + Vin + "\r\nPCM=12200411\r\nRev98=0\r\n" +
                "[COMMENTS],1\r\nTEXT=\"Synthetic\"\r\n" +
                "[HISTORY],2\r\nTEXT=\"12/21/26\",,,\"Spark\",\"+2\"\r\nTEXT=\"12/22/26\",,,\"Idle\",\"-1\"\r\n"));
            if (metadataEnd)
                o.Raw(Encoding.ASCII.GetBytes("[End_Of_Meta_Data],0\r\n"));
            foreach (byte[] flash in images)
            {
                //stored[s] = flash[s with its address bits in reverse order], nibbles swapped, xor the number of set bits in s
                int bits = 0;
                while (1 << bits < flash.Length)
                    bits++;
                if (1 << bits != flash.Length)
                    throw new ArgumentException(".tun images have a power of two size");
                byte[] stored = new byte[flash.Length];
                for (int s = 0; s < stored.Length; s++)
                {
                    int reversed = 0, ones = 0;
                    for (int b = 0; b < bits; b++)
                        if ((s >> b & 1) != 0)
                        {
                            reversed |= 1 << (bits - 1 - b);
                            ones++;
                        }
                    stored[s] = (byte)((flash[reversed] / 16 + flash[reversed] % 16 * 16) ^ ones);
                }
                o.Raw(stored);
            }

            byte[] plain = o.ToArray();
            Output z = new Output(0);
            z.U8(0x78);
            z.U8(0x01);
            z.Raw(StoredDeflate(plain));
            uint a = 1, c = 0;
            foreach (byte v in plain)
            {
                a = (a + v) % 65521;
                c = (c + a) % 65521;
            }
            uint adler = c << 16 | a;
            for (int shift = 24; shift >= 0; shift -= 8)
                z.U8((byte)(adler >> shift));
            return z.ToArray();
        }

        /// <summary>Deflate stream (RFC 1951) made of uncompressed blocks only</summary>
        private static byte[] StoredDeflate(byte[] data)
        {
            Output o = new Output(0);
            int at = 0;
            do
            {
                int n = Math.Min(0xFFFF, data.Length - at);
                o.U8(at + n == data.Length ? (byte)1 : (byte)0);
                o.U16((ushort)n);
                o.U16((ushort)~n);
                o.Raw(data, at, n);
                at += n;
            }
            while (at < data.Length);
            return o.ToArray();
        }

        //---------------------------------------------------------------- .phz: ZIP with manifest.json and one folder per controller

        private static byte[] Phz(List<byte[]> images, bool wrongHash)
        {
            List<string> controllers = new List<string>
            {
                //Without stored bytes: a reference that cannot be opened
                "{ \"id\": 7, \"type\": \"TCM\", \"images\": [ { \"target\": \"main\", \"osid\": 24215650, \"size\": 1048576 } ] }"
            };
            List<KeyValuePair<string, byte[]>> entries = new List<KeyValuePair<string, byte[]>>();
            for (int i = 0; i < images.Count; i++)
            {
                byte[] hash;
                using (SHA256 sha = SHA256.Create())
                    hash = sha.ComputeHash(images[i]);
                if (wrongHash)
                    hash[0] ^= 1;
                int id = 2 + i;
                controllers.Add("{ \"id\": " + id + ", \"type\": \"PCM\", \"moduleType\": \"M" + id + "\", \"note\": \"\\u00e4 \\\"quoted\\\"\", \"images\": [ " +
                    "{ \"target\": \"slave\", \"file\": \"slave.bin\", \"size\": 3 }, " +
                    "{ \"target\": \"MAIN\", \"file\": \"flash.bin\", \"osid\": 12593358, \"size\": " + images[i].Length +
                    ", \"sha256\": \"" + string.Concat(hash.Select(b => b.ToString("X2")).ToArray()) + "\" } ] }");
                entries.Add(new KeyValuePair<string, byte[]>(id + "/slave.bin", new byte[] { 1, 2, 3 }));
                entries.Add(new KeyValuePair<string, byte[]>(id + "/flash.bin", images[i]));
            }
            string manifest = "{\n  \"format\": \"pcmhammer/package\",\n  \"formatVersion\": 1,\n  \"created\": \"2026-12-22T00:00:00Z\",\n  \"controllers\": [\n    " +
                string.Join(",\n    ", controllers.ToArray()) + "\n  ]\n}\n";
            entries.Insert(0, new KeyValuePair<string, byte[]>("manifest.json", Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(manifest)).ToArray()));
            entries.Insert(1, new KeyValuePair<string, byte[]>("readme.txt", Encoding.ASCII.GetBytes("Synthetic package\r\n")));

            Output zip = new Output(0), directory = new Output(0);
            foreach (KeyValuePair<string, byte[]> e in entries)
            {
                bool deflate = e.Key.EndsWith(".bin", StringComparison.Ordinal);
                byte[] name = Encoding.ASCII.GetBytes(e.Key), packed = deflate ? StoredDeflate(e.Value) : e.Value;
                Output common = new Output(0);
                common.U16(20);                             //Version needed
                common.U16(0);                              //Flags
                common.U16(deflate ? (ushort)8 : (ushort)0);
                common.U16(0);                              //Time 00:00
                common.U16((2026 - 1980) << 9 | 12 << 5 | 22);
                common.U32(Crc32(e.Value));
                common.U32((uint)packed.Length);
                common.U32((uint)e.Value.Length);
                common.U16((ushort)name.Length);
                common.U16(0);                              //Extra field

                directory.U32(0x02014B50);
                directory.U16(20);
                directory.Raw(common.ToArray());
                directory.U16(0);                           //Comment
                directory.U16(0);                           //Disk
                directory.U16(0);
                directory.U32(0);
                directory.U32((uint)zip.Length);
                directory.Raw(name);

                zip.U32(0x04034B50);
                zip.Raw(common.ToArray());
                zip.Raw(name);
                zip.Raw(packed);
            }
            uint start = (uint)zip.Length;
            zip.Raw(directory.ToArray());
            zip.U32(0x06054B50);
            zip.U32(0);
            zip.U16((ushort)entries.Count);
            zip.U16((ushort)entries.Count);
            zip.U32((uint)directory.Length);
            zip.U32(start);
            zip.U16(0);
            return zip.ToArray();
        }

        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            return ~crc;
        }

        //---------------------------------------------------------------- .ols and .kp

        private const uint VersionTable = 0x42007899, MapList = 0x11883377, FolderList = 0x98638811;

        /// <summary>Format 113: all versions in one block, texts end with NUL, map addresses are file offsets of the image</summary>
        private static byte[] OlsOldLayout(List<byte[]> versions)
        {
            Output o = OlsHeader(113);
            uint table = (uint)o.Length + 12;
            o.U32((uint)versions.Count - 1);
            o.U32(table);                       //The first version starts after the marker
            o.U32((uint)versions[0].Length);
            o.U32(VersionTable);
            foreach (byte[] v in versions)
                o.Raw(v);
            OlsMaps(o, 0);
            return o.Finish();
        }

        /// <summary>Format 464: a descriptor for every flash segment, no NUL after texts, map addresses are flash addresses.
        /// The descriptor takes the place of the first 76 bytes of the segment.</summary>
        private static byte[] OlsSegmented(List<byte[]> versions)
        {
            Output o = OlsHeader(464);
            uint firstBase = 0x800000;
            for (int v = 0; v < versions.Count; v++)
            {
                byte[] flash = versions[v];
                uint flashBase = v == 0 ? firstBase : 0;                    //A lower base starts a new version
                int[] starts = { 0, 0x30000, flash.Length };
                for (int s = 0; s + 1 < starts.Length; s++)
                {
                    long at = o.Length;
                    o.Raw(new byte[26]);
                    o.Raw(Encoding.ASCII.GetBytes("SYNTHETIC1"));           //10 bytes project name
                    o.Raw(new byte[20]);
                    o.U32(flashBase + (uint)starts[s] | 0x80000000);
                    o.U32(flashBase + (uint)starts[s + 1] - 1 | 0x80000000);
                    o.U32(0xFADECAFE);
                    o.U32(0xCAFEAFFE);
                    o.Raw(new byte[76 - (int)(o.Length - at)]);
                    o.Raw(flash, starts[s] + 76, starts[s + 1] - starts[s] - 76);
                }
            }
            OlsMaps(o, firstBase);
            return o.Finish();
        }

        private static Output OlsHeader(uint format)
        {
            Output o = new Output(format);
            o.U32(11);
            o.Raw(Encoding.ASCII.GetBytes("WinOLS File\0"));
            o.U32(format);
            if (format >= 200)
                o.U32(0);                       //File size, filled in by Finish
            foreach (string s in new string[] { "Chevrolet", "Silverado", "2500HD", "2002", "Diesel", "6.6", "300", "-", "Flash", "Delphi", "P01",
                "", "12200411", "12593358", "Synthetic", "?" })
                o.Text(s);
            o.U32(1797897600);                  //Created and modified, UTC seconds
            o.U32(1797901200);
            foreach (string s in new string[] { "synthetic.ols", "OLS 5.0 (Windows)", "", "Original", Vin, "LB7", "" })
                o.Text(s);
            o.Text("1024");
            return o;
        }

        private static void OlsMaps(Output o, uint flashBase)
        {
            o.U32(MapList);
            o.U8(0);
            o.U32(2);
            //16 bit big endian map, 4 columns x 3 rows. One axis in the image, the other with values in the project
            OlsMap(o, "KFTEST", "Torque limit", "Torque", "Nm", 0, 2, true, 3, 4, 0.5, -10, flashBase + 0x9000, 24, 1,
                () => OlsAxis(o, "Load", "%", 0.25, 1, 4, 0, 0, new float[] { 10, 20, 40.5f }),
                () => OlsAxis(o, "Speed", "rpm", 8, 0, 1, flashBase + 0x8FF8, 3, null));
            o.Raw(new byte[] { 1, 1, 1 });
            //8 bit value without a name, with texts for its values
            OlsMap(o, "", "Gearbox type", "Type", "", 5, 1, false, 1, 1, 1, 0, flashBase + 0x9100, 1, 0,
                () => OlsAxis(o, "", "", 1, 0, 0, 0, 0, null),
                () => OlsAxis(o, "", "", 1, 0, 0, 0, 0, null));
            o.Raw(new byte[] { 1, 1, 1 });
            o.U32(0xFFFFFFFF);
            o.Raw(new byte[40]);
            o.U32(2);
            o.U32(0);
            o.U32(1);
            o.U32(0);
            o.Text("Manual");
            o.Text("Automatic");

            o.U32(FolderList);
            o.U32(2);
            o.U32(1);
            o.U32(0x2329);
            o.Text("Hexdump");
            o.U32(5);
            o.U32(0x2328);
            o.Text("GEARS: \"Transmission\"");
        }

        private static void OlsMap(Output o, string name, string description, string label, string unit, uint folder, uint type, bool signed, int rows, int columns,
            double scale, double offset, uint address, uint bytes, uint decimals, Action rowAxis, Action columnAxis)
        {
            o.Names(description);
            o.U32(rows * columns == 1 ? 2u : 5u);                       //Kind
            o.U32(0);
            o.U32(type);
            o.U32(0);
            o.U32(10);                                                  //Radix
            o.U32(folder);
            o.Text(name);
            o.Since(298, 4);
            o.Since(299, 4);
            o.Since(94, 4);
            o.Since(74, 1);
            o.Since(123, 4);
            foreach (double range in new double[] { 0, 255, -1000, 1000, 0, 0 })
                o.F64(range);                                           //Minimum and maximum for 8, 16 and 32 bit cells
            o.Since(300, 48);
            o.U8(0);                                                    //Reciprocal
            o.U8(signed ? (byte)1 : (byte)0);
            o.U8(0);                                                    //Difference
            o.U8(0);                                                    //Percent
            o.U32((uint)rows);
            o.U32((uint)columns);
            o.U32(0);
            o.U32(0);
            o.U32(decimals);
            o.Text(label);
            o.Text(unit);
            o.F64(scale);
            o.F64(offset);
            o.U32(address);
            o.U32(address + bytes);
            o.U32(0);
            if (o.Format >= 264)
                o.F64(1);                                               //Divider
            o.U32(0);
            o.Since(105, 16);
            rowAxis();
            columnAxis();
        }

        private static void OlsAxis(Output o, string name, string unit, double scale, double offset, uint source, uint address, uint type, float[] values)
        {
            o.Names(name);
            o.Text(unit);
            o.F64(scale);
            o.F64(offset);
            o.U32(source);
            o.U32(address);
            o.U32(type);
            o.U32(0);
            o.U32(10);
            o.U8(0);                                                    //Mirror
            o.U8(0);
            if (o.Format >= 264)
                o.F64(1);                                               //Divider
            o.Since(241, 4);
            o.U32(2);                                                   //Decimals
            o.U8(0);
            o.U32(values == null ? 0 : 4 * (uint)values.Length);
            if (values != null)
                foreach (float v in values)
                    o.Raw(BitConverter.GetBytes(v));
            o.U32(0);
            o.U32(0);                                                   //Second address
            if (o.Format >= 354)
                o.Text("");
            o.Since(372, 4);                                            //Number of text labels
            o.Since(440, 4);
        }

        /// <summary>Little endian writer. Format is the .ols format version.</summary>
        private sealed class Output
        {
            private readonly MemoryStream ms = new MemoryStream();
            public readonly uint Format;
            public Output(uint format) { Format = format; }
            public long Length { get { return ms.Length; } }
            public byte[] ToArray() { return ms.ToArray(); }

            public void Raw(byte[] d) { ms.Write(d, 0, d.Length); }
            public void Raw(byte[] d, int start, int count) { ms.Write(d, start, count); }
            public void U8(byte v) { ms.WriteByte(v); }
            public void U16(ushort v) { U8((byte)v); U8((byte)(v >> 8)); }
            public void U32(uint v) { U16((ushort)v); U16((ushort)(v >> 16)); }
            public void F64(double v)
            {
                ulong u = (ulong)BitConverter.DoubleToInt64Bits(v);
                U32((uint)u);
                U32((uint)(u >> 32));
            }

            /// <summary>Unused bytes which exist since this format version</summary>
            public void Since(uint format, int bytes)
            {
                if (Format >= format)
                    Raw(new byte[bytes]);
            }

            public void Text(string s)
            {
                if (Format >= 439 && (s == "-" || s == "?" || s == "%"))
                {
                    U32(s == "-" ? 0xFFFFFFFF : s == "?" ? 0xFFFFFFFE : 0xFFFFFFFD);
                    return;
                }
                U32((uint)s.Length);
                Raw(Encoding.ASCII.GetBytes(s));
                if (Format < 439 && s.Length > 0)
                    U8(0);
            }

            /// <summary>Text with an empty list of its translations</summary>
            public void Names(string s)
            {
                Text(s);
                Since(345, 8);
                Since(330, 4);
            }

            public byte[] Finish()
            {
                byte[] file = ToArray();
                if (Format >= 200)
                    BitConverter.GetBytes((uint)file.Length).CopyTo(file, 0x14);
                return file;
            }
        }
    }
}
