using System.IO;
using System.Text;

namespace NotepadWin11;

/// <summary>
/// Адаптивное арифметическое кодирование для формата .txtz.
/// Полностью бинарно совместимо с C++ compact_save.h (сигнатура "CMHS").
/// </summary>
public static class CompactSave
{
    public const uint Magic = 0x53484D43u; // "CMHS" (little-endian)
    private const uint MaxTotal = 1u << 30;
    private const ulong Half = 0x80000000UL;
    private const ulong Quarter = 0x40000000UL;
    private const ulong ThreeQ = 0xC0000000UL;

    private sealed class BitWriter
    {
        private readonly Stream _stream;
        private uint _buf;
        private int _bits;

        public BitWriter(Stream stream) => _stream = stream;

        public void PutBit(int b)
        {
            _buf = (_buf << 1) | (uint)(b & 1);
            if (++_bits == 8)
            {
                _stream.WriteByte((byte)_buf);
                _buf = 0;
                _bits = 0;
            }
        }

        public void Flush()
        {
            if (_bits != 0)
            {
                _buf <<= (8 - _bits);
                _stream.WriteByte((byte)_buf);
                _buf = 0;
                _bits = 0;
            }
        }
    }

    private sealed class BitReader
    {
        private readonly byte[] _data;
        private int _pos;
        private uint _buf;
        private int _bits;

        public BitReader(byte[] data, int offset)
        {
            _data = data;
            _pos = offset;
        }

        public int GetBit()
        {
            if (_bits == 0)
            {
                int c = _pos < _data.Length ? _data[_pos++] : 0;
                _buf = (uint)c;
                _bits = 8;
            }
            --_bits;
            return (int)((_buf >> _bits) & 1u);
        }
    }

    private sealed class AdaptiveModel
    {
        public readonly List<uint> Syms = new();
        public readonly List<uint> Freq = new();
        public uint EscFreq = 1;
        public uint Total = 1;
        private readonly Dictionary<uint, int> _index = new();

        public int AlphabetSize => Syms.Count + 1;

        public int Find(uint cp) => _index.TryGetValue(cp, out int idx) ? idx : -1;

        public void Add(uint cp)
        {
            _index[cp] = Syms.Count;
            Syms.Add(cp);
            Freq.Add(1);
            ++Total;
        }

        public uint GetFreq(int i) => i == Syms.Count ? EscFreq : Freq[i];

        public void Cum(int i, out uint lo, out uint hi)
        {
            lo = 0;
            for (int k = 0; k < i; ++k) lo += Freq[k];
            hi = lo + GetFreq(i);
        }

        public void Update(int i)
        {
            if (i == Syms.Count) ++EscFreq;
            else ++Freq[i];
            ++Total;
            if (Total > MaxTotal) Rescale();
        }

        private void Rescale()
        {
            Total = 0;
            for (int k = 0; k < Freq.Count; ++k)
            {
                Freq[k] = (Freq[k] + 1) / 2;
                Total += Freq[k];
            }
            EscFreq = (EscFreq + 1) / 2;
            Total += EscFreq;
        }
    }

    private sealed class ArithEncoder
    {
        private readonly BitWriter _bw;
        private ulong _low;
        private ulong _high = 0xFFFFFFFFUL;
        private ulong _pending;

        public ArithEncoder(BitWriter bw) => _bw = bw;

        private void OutBit(int b)
        {
            _bw.PutBit(b);
            while (_pending > 0)
            {
                _bw.PutBit(b ^ 1);
                --_pending;
            }
        }

        private void Renorm()
        {
            for (;;)
            {
                if (_high < Half)
                {
                    OutBit(0);
                }
                else if (_low >= Half)
                {
                    OutBit(1);
                    _low -= Half;
                    _high -= Half;
                }
                else if (_low >= Quarter && _high < ThreeQ)
                {
                    ++_pending;
                    _low -= Quarter;
                    _high -= Quarter;
                }
                else
                {
                    break;
                }

                _low = (_low << 1) & 0xFFFFFFFFUL;
                _high = ((_high << 1) | 1UL) & 0xFFFFFFFFUL;
            }
        }

        public void Encode(int sym, AdaptiveModel m)
        {
            m.Cum(sym, out uint lo, out uint hi);
            ulong range = _high - _low + 1UL;
            _high = _low + (range * hi) / m.Total - 1UL;
            _low = _low + (range * lo) / m.Total;
            Renorm();
            m.Update(sym);
        }

        public void EncodeRaw(uint v, int nbits)
        {
            for (int i = nbits - 1; i >= 0; --i)
            {
                int b = (int)((v >> i) & 1u);
                ulong range = _high - _low + 1UL;
                if (b == 0) _high = _low + range / 2UL - 1UL;
                else _low = _low + range / 2UL;
                Renorm();
            }
        }

        public void Flush()
        {
            ++_pending;
            if (_low < Quarter) OutBit(0);
            else OutBit(1);
            _bw.Flush();
        }
    }

    private sealed class ArithDecoder
    {
        private readonly BitReader _br;
        private ulong _low;
        private ulong _high = 0xFFFFFFFFUL;
        private ulong _value;

        public ArithDecoder(BitReader br)
        {
            _br = br;
            for (int i = 0; i < 32; ++i)
                _value = (_value << 1) | (ulong)_br.GetBit();
        }

        private void Renorm()
        {
            for (;;)
            {
                if (_high < Half)
                {
                    // nop
                }
                else if (_low >= Half)
                {
                    _low -= Half;
                    _high -= Half;
                    _value -= Half;
                }
                else if (_low >= Quarter && _high < ThreeQ)
                {
                    _low -= Quarter;
                    _high -= Quarter;
                    _value -= Quarter;
                }
                else
                {
                    break;
                }

                _low = (_low << 1) & 0xFFFFFFFFUL;
                _high = ((_high << 1) | 1UL) & 0xFFFFFFFFUL;
                _value = ((_value << 1) | (ulong)_br.GetBit()) & 0xFFFFFFFFUL;
            }
        }

        public int Decode(AdaptiveModel m)
        {
            ulong range = _high - _low + 1UL;
            ulong scaled = ((_value - _low + 1UL) * m.Total - 1UL) / range;

            int sym = 0;
            uint acc = 0;
            int alphabetSize = m.AlphabetSize;
            for (; sym < alphabetSize; ++sym)
            {
                uint f = m.GetFreq(sym);
                if (scaled < (ulong)acc + f) break;
                acc += f;
            }

            m.Cum(sym, out uint lo, out uint hi);
            _high = _low + (range * hi) / m.Total - 1UL;
            _low = _low + (range * lo) / m.Total;
            Renorm();
            m.Update(sym);
            return sym;
        }

        public uint DecodeRaw(int nbits)
        {
            uint v = 0;
            for (int i = 0; i < nbits; ++i)
            {
                ulong range = _high - _low + 1UL;
                ulong half = _low + range / 2UL;
                int b;
                if (_value < half)
                {
                    _high = half - 1UL;
                    b = 0;
                }
                else
                {
                    _low = half;
                    b = 1;
                }
                Renorm();
                v = (v << 1) | (uint)b;
            }
            return v;
        }
    }

    public static bool Save(string path, string text, out long compressedBytes)
    {
        compressedBytes = 0;
        try
        {
            var cps = new List<uint>(text.Length);
            for (int i = 0; i < text.Length; ++i)
            {
                uint c = text[i];
                if (c >= 0xD800 && c <= 0xDBFF && i + 1 < text.Length)
                {
                    uint c2 = text[i + 1];
                    if (c2 >= 0xDC00 && c2 <= 0xDFFF)
                    {
                        c = 0x10000u + ((c - 0xD800u) << 10) + (c2 - 0xDC00u);
                        ++i;
                    }
                }
                cps.Add(c);
            }

            using var ms = new MemoryStream();
            using (var bin = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                bin.Write(Magic);
                bin.Write((ulong)cps.Count);
            }

            var bw = new BitWriter(ms);
            var enc = new ArithEncoder(bw);
            var model = new AdaptiveModel();

            foreach (uint cp in cps)
            {
                int idx = model.Find(cp);
                if (idx >= 0)
                {
                    enc.Encode(idx, model);
                }
                else
                {
                    enc.Encode(model.Syms.Count, model); // ESC
                    enc.EncodeRaw(cp, 21);               // 21-битный код Unicode
                    model.Add(cp);
                }
            }
            enc.Flush();

            byte[] payload = ms.ToArray();
            byte[] compressed = ms.ToArray();
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(text);

            // Если текст случайно начинается с "CMHS", принудительно сохраняем в сжатом виде,
            // чтобы при загрузке не перепутать сырой UTF-8 с заголовком сжатия
            bool startsWithMagic = utf8Bytes.Length >= 4 &&
                                   BitConverter.ToUInt32(utf8Bytes, 0) == Magic;

            byte[] output = (compressed.Length < utf8Bytes.Length || startsWithMagic)
                ? compressed
                : utf8Bytes;

            File.WriteAllBytes(path, output);
            compressedBytes = output.Length;
            return true;

            File.WriteAllBytes(path, payload);
            compressedBytes = payload.Length;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool Load(string path, out string text, out long compressedBytes)
    {
        text = string.Empty;
        compressedBytes = 0;
        try
        {
            byte[] data = File.ReadAllBytes(path);
            compressedBytes = data.Length;

            // Если нет заголовка "CMHS" — значит файл сохранён в режиме быстрого UTF-8 без сжатия
            if (data.Length < 12 || BitConverter.ToUInt32(data, 0) != Magic)
            {
                text = Encoding.UTF8.GetString(data);
                return true;
            }

            uint magic = BitConverter.ToUInt32(data, 0);
            if (magic != Magic) return false;

            ulong len = BitConverter.ToUInt64(data, 4);
            if (len > int.MaxValue) return false;

            var br = new BitReader(data, 12);
            var dec = new ArithDecoder(br);
            var model = new AdaptiveModel();
            var sb = new StringBuilder((int)Math.Min(len, 1_000_000));

            for (ulong i = 0; i < len; ++i)
            {
                int sym = dec.Decode(model);
                uint cp;
                if (sym == model.Syms.Count)
                {
                    cp = dec.DecodeRaw(21);
                    model.Add(cp);
                }
                else
                {
                    cp = model.Syms[sym];
                }

                if (cp < 0x10000u)
                {
                    sb.Append((char)cp);
                }
                else
                {
                    cp -= 0x10000u;
                    sb.Append((char)(0xD800u + (cp >> 10)));
                    sb.Append((char)(0xDC00u + (cp & 0x3FFu)));
                }
            }

            text = sb.ToString();
            return true;
        }
        catch
        {
            return false;
        }
    }
}