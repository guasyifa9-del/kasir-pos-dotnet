using System.Text;

namespace KasirApp.Web.Services
{
    /// <summary>
    /// Membangun urutan byte perintah ESC/POS untuk printer thermal.
    /// Encoding ASCII — semua karakter non-ASCII diubah jadi spasi biasa.
    /// </summary>
    public class EscPosBuilder
    {
        private readonly List<byte> _buffer = new();
        private readonly int _columns;

        // ESC/POS Constants
        private static readonly byte[] CMD_INIT = { 0x1B, 0x40 };                  // ESC @  Initialize
        private static readonly byte[] CMD_BOLD_ON = { 0x1B, 0x45, 0x01 };         // ESC E 1
        private static readonly byte[] CMD_BOLD_OFF = { 0x1B, 0x45, 0x00 };        // ESC E 0
        private static readonly byte[] CMD_DOUBLE_ON = { 0x1D, 0x21, 0x11 };       // GS ! 0x11 double height+width
        private static readonly byte[] CMD_DOUBLE_OFF = { 0x1D, 0x21, 0x00 };      // GS ! 0x00 normal
        private static readonly byte[] CMD_ALIGN_CENTER = { 0x1B, 0x61, 0x01 };    // ESC a 1
        private static readonly byte[] CMD_ALIGN_LEFT = { 0x1B, 0x61, 0x00 };      // ESC a 0
        private static readonly byte[] CMD_ALIGN_RIGHT = { 0x1B, 0x61, 0x02 };     // ESC a 2
        private static readonly byte[] CMD_FEED_CUT = { 0x1D, 0x56, 0x41, 0x03 };  // GS V 65 3  partial cut
        private static readonly byte[] CMD_LF = { 0x0A };                          // Line feed

        private bool _isDoubleWidth = false;

        public EscPosBuilder(int columns = 32)
        {
            _columns = columns;
        }

        public EscPosBuilder Init()
        {
            _isDoubleWidth = false;
            _buffer.AddRange(CMD_INIT);
            return this;
        }

        public EscPosBuilder AlignCenter()
        {
            _buffer.AddRange(CMD_ALIGN_CENTER);
            return this;
        }

        public EscPosBuilder AlignLeft()
        {
            _buffer.AddRange(CMD_ALIGN_LEFT);
            return this;
        }

        public EscPosBuilder AlignRight()
        {
            _buffer.AddRange(CMD_ALIGN_RIGHT);
            return this;
        }

        public EscPosBuilder BoldOn()
        {
            _buffer.AddRange(CMD_BOLD_ON);
            return this;
        }

        public EscPosBuilder BoldOff()
        {
            _buffer.AddRange(CMD_BOLD_OFF);
            return this;
        }

        public EscPosBuilder DoubleOn()
        {
            _isDoubleWidth = true;
            _buffer.AddRange(CMD_DOUBLE_ON);
            return this;
        }

        public EscPosBuilder DoubleOff()
        {
            _isDoubleWidth = false;
            _buffer.AddRange(CMD_DOUBLE_OFF);
            return this;
        }

        /// <summary>Lebar kolom efektif karakter saat ini (berubah jadi separuh jika double-width aktif).</summary>
        public int EffectiveColumns => _isDoubleWidth ? Math.Max(1, _columns / 2) : _columns;

        public EscPosBuilder LineFeed(int count = 1)
        {
            for (int i = 0; i < count; i++)
                _buffer.AddRange(CMD_LF);
            return this;
        }

        /// <summary>Cetak teks ASCII (non-ASCII → spasi). Otomatis append LF.</summary>
        public EscPosBuilder Text(string text)
        {
            _buffer.AddRange(ToAsciiBytes(text));
            _buffer.AddRange(CMD_LF);
            return this;
        }

        /// <summary>Cetak teks tanpa LF di akhir.</summary>
        public EscPosBuilder TextRaw(string text)
        {
            _buffer.AddRange(ToAsciiBytes(text));
            return this;
        }

        /// <summary>Garis dashes penuh satu baris.</summary>
        public EscPosBuilder Separator(char ch = '-')
        {
            AlignLeft();
            _buffer.AddRange(ToAsciiBytes(new string(ch, EffectiveColumns)));
            _buffer.AddRange(CMD_LF);
            return this;
        }

        /// <summary>Teks rata tengah menggunakan perintah hardware ESC/POS (ESC a 1) tanpa spasi manual.</summary>
        public EscPosBuilder CenterText(string text)
        {
            var safeText = SanitizeAscii(text).Trim();
            if (string.IsNullOrEmpty(safeText))
            {
                return LineFeed();
            }

            AlignCenter();
            int maxW = EffectiveColumns;
            var lines = WrapWords(safeText, maxW);
            foreach (var line in lines)
            {
                _buffer.AddRange(ToAsciiBytes(line));
                _buffer.AddRange(CMD_LF);
            }
            return this;
        }

        /// <summary>Dua kolom: kiri rata kiri, kanan rata kanan, satu baris.</summary>
        public EscPosBuilder TwoColumn(string left, string right)
        {
            AlignLeft();
            var l = SanitizeAscii(left);
            var r = SanitizeAscii(right);
            int cols = EffectiveColumns;
            int gap = cols - l.Length - r.Length;
            if (gap < 1)
            {
                // Potong kiri jika terlalu panjang
                int maxLeft = cols - r.Length - 1;
                if (maxLeft < 1) maxLeft = 1;
                l = l.Length > maxLeft ? l[..maxLeft] : l;
                gap = cols - l.Length - r.Length;
                if (gap < 0) gap = 0;
            }
            _buffer.AddRange(ToAsciiBytes(l + new string(' ', gap) + r));
            _buffer.AddRange(CMD_LF);
            return this;
        }

        /// <summary>Tiga kolom: kiri, tengah, kanan.</summary>
        public EscPosBuilder ThreeColumn(string left, string center, string right, int centerWidth = 6)
        {
            AlignLeft();
            var l = SanitizeAscii(left);
            var c = SanitizeAscii(center);
            var r = SanitizeAscii(right);
            int cols = EffectiveColumns;

            int leftWidth = cols - centerWidth - r.Length;
            if (leftWidth < 1) leftWidth = 1;

            l = l.Length > leftWidth ? l[..leftWidth] : l.PadRight(leftWidth);
            c = c.Length > centerWidth ? c[..centerWidth] : c.PadRight(centerWidth);

            _buffer.AddRange(ToAsciiBytes(l + c + r));
            _buffer.AddRange(CMD_LF);
            return this;
        }

        /// <summary>Teks yang di-wrap sesuai lebar kolom, rata kiri.</summary>
        public EscPosBuilder WrapLine(string text)
        {
            AlignLeft();
            var safeText = SanitizeAscii(text);
            int maxW = EffectiveColumns;
            var lines = WrapWords(safeText, maxW);
            foreach (var line in lines)
            {
                _buffer.AddRange(ToAsciiBytes(line));
                _buffer.AddRange(CMD_LF);
            }
            return this;
        }

        /// <summary>
        /// Cetak raster bit image via GS v 0 (mode 0 = normal).
        /// monoBytes = byte array monokrom 1-bit (MSB first), widthPx = lebar piksel (kelipatan 8).
        /// Kirim per strip untuk menghindari buffer overflow.
        /// </summary>
        public EscPosBuilder RasterImage(byte[] monoBytes, int widthPx, int heightPx)
        {
            // GS v 0 m xL xH yL yH d1...dk
            // m = 0 (normal), xL xH = bytes per line, yL yH = total lines
            int bytesPerLine = (widthPx + 7) / 8;
            int totalLines = heightPx;

            // Kirim per strip (misal 24 baris sekaligus) agar buffer printer tidak meluap
            int stripHeight = 24;
            for (int y = 0; y < totalLines; y += stripHeight)
            {
                int linesThisStrip = Math.Min(stripHeight, totalLines - y);

                // GS v 0
                _buffer.Add(0x1D);
                _buffer.Add(0x76);
                _buffer.Add(0x30);
                _buffer.Add(0x00); // m = 0 (normal)
                _buffer.Add((byte)(bytesPerLine & 0xFF));       // xL
                _buffer.Add((byte)((bytesPerLine >> 8) & 0xFF)); // xH
                _buffer.Add((byte)(linesThisStrip & 0xFF));     // yL
                _buffer.Add((byte)((linesThisStrip >> 8) & 0xFF)); // yH

                for (int line = y; line < y + linesThisStrip; line++)
                {
                    int offset = line * bytesPerLine;
                    int count = Math.Min(bytesPerLine, monoBytes.Length - offset);
                    if (count > 0)
                        _buffer.AddRange(monoBytes.AsSpan(offset, count).ToArray());
                    // Pad jika kurang
                    for (int p = count; p < bytesPerLine; p++)
                        _buffer.Add(0x00);
                }
            }

            return this;
        }

        /// <summary>Cetak barcode Code128 ESC/POS (GS k 73 ...). Khusus printer 80mm.</summary>
        public EscPosBuilder BarcodeCode128(string content)
        {
            if (string.IsNullOrWhiteSpace(content)) return this;
            // PENTING: Printer thermal 58mm (lebar 384 dot) tidak memiliki ruang fisik untuk barcode 1D nomor nota panjang (>20 karakter).
            // Chipset printer 58mm ekonomis (Iware, RPP02N, POS-58) juga tidak mendukung Code128 GS k 73 dan mencetak simbol acak (Φ├⌂≤!¼÷∅⌐).
            if (_columns <= 32) return this;

            var safe = SanitizeAscii(content).Trim();
            if (safe.Length == 0) return this;

            AlignCenter();
            // GS h 50 (tinggi barcode ~6mm)
            _buffer.AddRange(new byte[] { 0x1D, 0x68, 50 });
            // GS w 2 (lebar modul)
            _buffer.AddRange(new byte[] { 0x1D, 0x77, 2 });
            // GS H 2 (teks nomor di bawah barcode)
            _buffer.AddRange(new byte[] { 0x1D, 0x48, 2 });
            // GS f 0 (font A)
            _buffer.AddRange(new byte[] { 0x1D, 0x66, 0 });

            // GS k 73 n {B data
            var bytes = Encoding.ASCII.GetBytes(safe);
            byte totalLen = (byte)(bytes.Length + 2);
            _buffer.AddRange(new byte[] { 0x1D, 0x6B, 73, totalLen, 0x7B, 0x42 });
            _buffer.AddRange(bytes);
            _buffer.AddRange(CMD_LF);
            AlignLeft();
            return this;
        }

        /// <summary>Potong kertas (partial cut). Kalau tidak ada cutter, feed 4 baris.</summary>
        public EscPosBuilder CutOrFeed(bool hasCutter)
        {
            AlignLeft();
            if (hasCutter)
            {
                LineFeed(2);
                _buffer.AddRange(CMD_FEED_CUT);
            }
            else
            {
                LineFeed(4);
            }
            return this;
        }

        public byte[] Build()
        {
            return _buffer.ToArray();
        }

        // ---- Helpers ----

        /// <summary>Ubah karakter non-ASCII (termasuk NBSP) jadi spasi biasa.</summary>
        private static string SanitizeAscii(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text)
            {
                if (ch == '\u00A0') // &nbsp;
                    sb.Append(' ');
                else if (ch >= 32 && ch <= 126)
                    sb.Append(ch);
                else if (ch == '\n' || ch == '\r')
                    sb.Append(ch);
                else
                    sb.Append(' ');
            }
            return sb.ToString();
        }

        private static byte[] ToAsciiBytes(string text)
        {
            return Encoding.ASCII.GetBytes(SanitizeAscii(text));
        }

        /// <summary>Bungkus teks berdasarkan batas spasi kata (word wrap) agar kata tidak terpotong sembarangan.</summary>
        private static List<string> WrapWords(string text, int maxWidth)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                result.Add("");
                return result;
            }

            var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (var rawLine in rawLines)
            {
                var trimmedLine = rawLine.Trim();
                if (string.IsNullOrEmpty(trimmedLine))
                {
                    result.Add("");
                    continue;
                }

                var words = trimmedLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var currentLine = new StringBuilder();

                foreach (var word in words)
                {
                    if (currentLine.Length == 0)
                    {
                        if (word.Length <= maxWidth)
                        {
                            currentLine.Append(word);
                        }
                        else
                        {
                            for (int i = 0; i < word.Length; i += maxWidth)
                            {
                                int len = Math.Min(maxWidth, word.Length - i);
                                if (i + maxWidth >= word.Length)
                                    currentLine.Append(word.Substring(i, len));
                                else
                                    result.Add(word.Substring(i, len));
                            }
                        }
                    }
                    else
                    {
                        if (currentLine.Length + 1 + word.Length <= maxWidth)
                        {
                            currentLine.Append(' ').Append(word);
                        }
                        else
                        {
                            result.Add(currentLine.ToString());
                            currentLine.Clear();
                            if (word.Length <= maxWidth)
                            {
                                currentLine.Append(word);
                            }
                            else
                            {
                                for (int i = 0; i < word.Length; i += maxWidth)
                                {
                                    int len = Math.Min(maxWidth, word.Length - i);
                                    if (i + maxWidth >= word.Length)
                                        currentLine.Append(word.Substring(i, len));
                                    else
                                        result.Add(word.Substring(i, len));
                                }
                            }
                        }
                    }
                }

                if (currentLine.Length > 0)
                {
                    result.Add(currentLine.ToString());
                }
            }

            return result;
        }

        private static List<string> WrapText(string text, int maxWidth) => WrapWords(text, maxWidth);
    }
}
