using System.Collections.Generic;
using System.Linq;

//This file is also compiled as C# 7.3, which has no nullable annotations
#pragma warning disable 8600, 8601, 8602, 8603, 8604, 8618, 8625, 8632

namespace UniversalPatcher.Testing
{
    /// <summary>What to type into the custom search of the Patcher window. The recording and the comparison search for the same.</summary>
    public static class WindowSearches
    {
        public sealed class Search
        {
            public string Button;
            public string Bytes;
            public string Start;
        }

        private static byte[] Bytes(byte[] image, int at)
        {
            byte[] bytes = new byte[System.Math.Min(8, image.Length - at)];
            System.Array.Copy(image, at, bytes, 0, bytes.Length);
            return bytes;
        }

        public static List<Search> For(byte[] image)
        {
            //Eight bytes from the middle of the image that are not all the same: "find all" shall not find thousands of places
            int at = image.Length / 2;
            while (at + 8 < image.Length && Bytes(image, at).Distinct().Count() < 5)
                at++;
            string[] part = Bytes(image, at).Select(b => b.ToString("X2")).ToArray();
            string all = string.Join(" ", part);
            if (part.Length > 2)
                part[2] = "*";
            string any = string.Join(" ", part), two = string.Join(" ", part.Take(2).ToArray());
            List<Search> searches = new List<Search>
            {
                new Search { Button = "Search", Bytes = two, Start = "0" },
                new Search { Button = "SearchNext", Bytes = two, Start = "0" },
                new Search { Button = "SearchNext", Bytes = two.ToLowerInvariant(), Start = "" },
                new Search { Button = "Search", Bytes = any, Start = (at + 1).ToString("X") },
                new Search { Button = "Search", Bytes = all, Start = at.ToString("x") },
                new Search { Button = "Search", Bytes = image[0].ToString("X2"), Start = "0" },
                new Search { Button = "Search", Bytes = image[image.Length - 1].ToString("X2"), Start = (image.Length - 1).ToString("X") },
                new Search { Button = "SearchNext", Bytes = "*", Start = "0" }
            };
            if (part.Distinct().Count() > 4)
                searches.Add(new Search { Button = "FindAll", Bytes = any, Start = "0" });
            return searches;
        }
    }
}
