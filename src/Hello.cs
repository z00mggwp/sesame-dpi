using System;
using System.Collections.Generic;
using System.Text;

namespace Sesame
{
    public enum HelloState { NotTls, NeedMore, Ok }

    /// <summary>Finds the name of the site in the first message of a TLS connection.</summary>
    public sealed class Hello
    {
        public string Host;
        public int NameOffset;
        public int NameLength;
        /// <summary>Length of the TLS record, with its header of five bytes.</summary>
        public int RecordLength;

        public static HelloState Parse(byte[] d, int length, out Hello hello)
        {
            hello = null;
            if (length < 1 || d[0] != 0x16) return HelloState.NotTls;
            if (length < 6) return HelloState.NeedMore;
            if (d[1] != 3 || d[5] != 1) return HelloState.NotTls;
            int record = 5 + (d[3] << 8 | d[4]);
            if (record > 5 + 16384 + 256 || record < 48) return HelloState.NotTls;
            if (length < record) return HelloState.NeedMore;
            var h = new Hello { RecordLength = record };
            hello = h;
            // Header 5, type and length 4, version 2, random 32
            int p = 43;
            if (!Skip(d, record, ref p, 1) || !Skip(d, record, ref p, 2) || !Skip(d, record, ref p, 1)) return HelloState.Ok;
            if (p + 2 > record) return HelloState.Ok;
            int end = Math.Min(record, p + 2 + (d[p] << 8 | d[p + 1]));
            p += 2;
            while (p + 4 <= end)
            {
                int type = d[p] << 8 | d[p + 1], size = d[p + 2] << 8 | d[p + 3];
                p += 4;
                if (p + size > end) break;
                if (type == 0 && size >= 5 && d[p + 2] == 0)
                {
                    int name = d[p + 3] << 8 | d[p + 4];
                    if (name > 0 && name <= size - 5)
                    {
                        h.NameOffset = p + 5;
                        h.NameLength = name;
                        h.Host = Encoding.ASCII.GetString(d, p + 5, name).ToLowerInvariant();
                    }
                    break;
                }
                p += size;
            }
            return HelloState.Ok;
        }

        private static bool Skip(byte[] d, int end, ref int p, int lengthBytes)
        {
            if (p + lengthBytes > end) return false;
            int n = 0;
            for (int i = 0; i < lengthBytes; i++) n = n << 8 | d[p + i];
            p += lengthBytes + n;
            return p <= end;
        }
    }

    public enum Method { None, Split, Record, Disorder, RecordDisorder, Chunks, RecordChunks }

    public sealed class Piece
    {
        public byte[] Data;
        /// <summary>Send it with a time to live of one hop: it is lost on the way, and Windows sends it again later.</summary>
        public bool Lost;
    }

    public static class Methods
    {
        /// <summary>The order in which they are tried: the ones that no server minds come first.</summary>
        public static readonly Method[] Order =
        {
            Method.Split, Method.Record, Method.Disorder, Method.RecordDisorder, Method.Chunks, Method.RecordChunks
        };

        public static List<Piece> Build(Method method, byte[] data, int length, Hello hello)
        {
            var whole = new byte[length];
            Buffer.BlockCopy(data, 0, whole, 0, length);
            var pieces = new List<Piece>();
            if (method == Method.None || hello == null || hello.NameLength < 2)
            {
                pieces.Add(new Piece { Data = whole });
                return pieces;
            }
            int name = hello.NameOffset, middle = name + hello.NameLength / 2;
            var cuts = new List<int>();
            if (method == Method.Chunks || method == Method.RecordChunks)
                for (int at = name; at < name + hello.NameLength; at += 3) cuts.Add(at);
            else cuts.Add(middle);

            if (method == Method.Record || method == Method.RecordDisorder || method == Method.RecordChunks)
            {
                List<int> newCuts;
                whole = Records(whole, hello.RecordLength, cuts, out newCuts);
                if (method == Method.Record)
                {
                    pieces.Add(new Piece { Data = whole });
                    return pieces;
                }
                cuts = newCuts;
            }
            int start = 0;
            foreach (int cut in cuts)
            {
                pieces.Add(new Piece { Data = Slice(whole, start, cut) });
                start = cut;
            }
            pieces.Add(new Piece { Data = Slice(whole, start, whole.Length) });
            if (method == Method.Disorder || method == Method.RecordDisorder) pieces[0].Lost = true;
            return pieces;
        }

        /// <summary>Puts one TLS message into several records. That is allowed by the standard.</summary>
        private static byte[] Records(byte[] data, int record, List<int> cuts, out List<int> newCuts)
        {
            newCuts = new List<int>();
            var result = new List<byte>(data.Length + 5 * cuts.Count);
            int start = 5;
            for (int i = 0; i <= cuts.Count; i++)
            {
                int end = i < cuts.Count ? cuts[i] : record;
                if (i > 0) newCuts.Add(result.Count);
                int size = end - start;
                result.Add(data[0]);
                result.Add(data[1]);
                result.Add(data[2]);
                result.Add((byte)(size >> 8));
                result.Add((byte)size);
                for (int k = start; k < end; k++) result.Add(data[k]);
                start = end;
            }
            for (int k = record; k < data.Length; k++) result.Add(data[k]);
            return result.ToArray();
        }

        private static byte[] Slice(byte[] d, int from, int to)
        {
            var part = new byte[to - from];
            Buffer.BlockCopy(d, from, part, 0, part.Length);
            return part;
        }
    }
}
