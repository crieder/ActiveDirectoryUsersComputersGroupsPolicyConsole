// ADUCGPC - Registry.pol (PReg, Version 1) lesen und schreiben.
// Aufbau: "PReg" 01 00 00 00, dann Einträge [Schlüssel;Wert;Typ;Größe;Daten] – Klammern, Semikolons und Texte in UTF-16LE.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Aducgpc
{
    public class PolEntry
    {
        public const int Sz = 1, ExpandSz = 2, Binary = 3, DWord = 4, MultiSz = 7, QWord = 11;
        public string Key, Value;
        public int Type;
        public byte[] Data = new byte[0];

        public static PolEntry Text(string key, string value, string text, bool expand = false)
        {
            return new PolEntry { Key = key, Value = value, Type = expand ? ExpandSz : Sz, Data = Encoding.Unicode.GetBytes(text + "\0") };
        }

        public static PolEntry Number(string key, string value, uint n) { return new PolEntry { Key = key, Value = value, Type = DWord, Data = BitConverter.GetBytes(n) }; }

        public static PolEntry Long(string key, string value, ulong n) { return new PolEntry { Key = key, Value = value, Type = QWord, Data = BitConverter.GetBytes(n) }; }

        public static PolEntry Multi(string key, string value, IEnumerable<string> lines)
        {
            return new PolEntry { Key = key, Value = value, Type = MultiSz, Data = Encoding.Unicode.GetBytes(string.Concat(lines.Select(l => l + "\0")) + "\0") };
        }

        // Löschmarke („**del.Name“, „**delvals.“): REG_SZ mit einem Leerzeichen, wie der Gruppenrichtlinien-Editor sie schreibt.
        public static PolEntry Marker(string key, string value) { return Text(key, value, " "); }

        public bool IsMarker { get { return Value != null && Value.StartsWith("**", StringComparison.Ordinal); } }

        public string AsText { get { return Type == Sz || Type == ExpandSz ? Encoding.Unicode.GetString(Data).TrimEnd('\0') : null; } }

        public uint? AsNumber
        {
            get
            {
                if (Type == DWord && Data.Length >= 4) return BitConverter.ToUInt32(Data, 0);
                if (Type == QWord && Data.Length >= 8) return (uint)BitConverter.ToUInt64(Data, 0);
                return null;
            }
        }

        public List<string> AsLines
        {
            get
            {
                if (Type != MultiSz) return new List<string>();
                return Encoding.Unicode.GetString(Data).Split('\0').Where(s => s.Length > 0).ToList();
            }
        }

        public string Display
        {
            get
            {
                switch (Type)
                {
                    case Sz: case ExpandSz: return AsText;
                    case DWord: case QWord: return Convert.ToString(Type == QWord ? BitConverter.ToUInt64(Data, 0) : AsNumber.GetValueOrDefault());
                    case MultiSz: return string.Join("; ", AsLines);
                    default: return BitConverter.ToString(Data);
                }
            }
        }

        public bool Same(string key, string value)
        {
            return string.Equals(Key, key, StringComparison.OrdinalIgnoreCase) && string.Equals(Value, value, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static class RegistryPol
    {
        const uint Signature = 0x67655250;   // "PReg"

        public static List<PolEntry> Read(byte[] b)
        {
            var list = new List<PolEntry>();
            if (b == null || b.Length < 8) return list;
            if (BitConverter.ToUInt32(b, 0) != Signature || BitConverter.ToUInt32(b, 4) != 1) throw new InvalidDataException(L.T("Die Datei Registry.pol hat kein gültiges Format."));
            int p = 8;
            while (p + 2 <= b.Length)
            {
                Expect(b, ref p, '[');
                var e = new PolEntry { Key = ReadString(b, ref p) };
                Expect(b, ref p, ';');
                e.Value = ReadString(b, ref p);
                Expect(b, ref p, ';');
                e.Type = (int)ReadUInt(b, ref p);
                Expect(b, ref p, ';');
                int size = (int)ReadUInt(b, ref p);
                Expect(b, ref p, ';');
                if (size < 0 || p + size > b.Length) throw new InvalidDataException(L.T("Registry.pol ist beschädigt (Datengröße)."));
                e.Data = new byte[size];
                Array.Copy(b, p, e.Data, 0, size);
                p += size;
                Expect(b, ref p, ']');
                list.Add(e);
            }
            return list;
        }

        public static byte[] Write(IEnumerable<PolEntry> entries)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Signature); w.Write(1u);
                foreach (PolEntry e in entries)
                {
                    Char(w, '['); w.Write(Encoding.Unicode.GetBytes((e.Key ?? "") + "\0"));
                    Char(w, ';'); w.Write(Encoding.Unicode.GetBytes((e.Value ?? "") + "\0"));
                    Char(w, ';'); w.Write((uint)e.Type);
                    Char(w, ';'); w.Write((uint)e.Data.Length);
                    Char(w, ';'); w.Write(e.Data);
                    Char(w, ']');
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        static void Char(BinaryWriter w, char c) { w.Write((ushort)c); }

        static void Expect(byte[] b, ref int p, char c)
        {
            if (p + 2 > b.Length || BitConverter.ToUInt16(b, p) != c) throw new InvalidDataException(L.T("Registry.pol ist beschädigt (erwartet „") + c + L.T("“ an Stelle ") + p + ").");
            p += 2;
        }

        static string ReadString(byte[] b, ref int p)
        {
            int start = p;
            while (p + 2 <= b.Length && BitConverter.ToUInt16(b, p) != 0) p += 2;
            string s = Encoding.Unicode.GetString(b, start, p - start);
            p += 2;   // Nullzeichen
            return s;
        }

        static uint ReadUInt(byte[] b, ref int p)
        {
            if (p + 4 > b.Length) throw new InvalidDataException(L.T("Registry.pol ist beschädigt."));
            uint v = BitConverter.ToUInt32(b, p);
            p += 4;
            return v;
        }
    }
}
