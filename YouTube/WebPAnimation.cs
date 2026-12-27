using System;
using System.Collections.Generic;

namespace YouTube
{
    // Reads WebP pictures and animations. YouTube sends the GIFs of comments only in this format
    // and Windows 10 Mobile has no codec for it. Plain C#, without any part of the screen.
    internal sealed class WebPAnimation
    {
        private sealed class Frame
        {
            public int X, Y, Width, Height, Duration;
            public bool Blends, Clears;
            public int Color, ColorEnd, Alpha = -1, AlphaEnd;
            public bool Lossless;
        }

        private const int MaxPixels = 4096 * 2048;
        private readonly byte[] _file;
        private readonly List<Frame> _frames = new List<Frame>();
        private readonly Vp8Picture _lossy = new Vp8Picture();
        private readonly Vp8LPicture _lossless = new Vp8LPicture();
        private byte[] _alpha = new byte[0];
        private int _next;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public int FrameCount { get { return _frames.Count; } }

        // Blue, green, red, alpha; colours already multiplied by the alpha.
        public byte[] Pixels { get; private set; }

        private WebPAnimation(byte[] file) { _file = file; }

        // Null when the file is something else or damaged.
        public static WebPAnimation Open(byte[] file)
        {
            if (file == null || file.Length < 20 || !IsTag(file, 0, "RIFF") || !IsTag(file, 8, "WEBP")) return null;
            var animation = new WebPAnimation(file);
            try { animation.ReadChunks(); }
            catch (IndexOutOfRangeException) { return null; }
            if (animation._frames.Count == 0 || animation.Width <= 0 || animation.Height <= 0
                || (long)animation.Width * animation.Height > MaxPixels) return null;
            animation.Pixels = new byte[animation.Width * animation.Height * 4];
            return animation;
        }

        private static bool IsTag(byte[] data, int at, string tag)
        {
            return at + 4 <= data.Length && data[at] == tag[0] && data[at + 1] == tag[1]
                && data[at + 2] == tag[2] && data[at + 3] == tag[3];
        }

        private int Read24(int at) { return _file[at] | _file[at + 1] << 8 | _file[at + 2] << 16; }

        private void ReadChunks()
        {
            var still = new Frame();
            for (var at = 12; at + 8 <= _file.Length;)
            {
                var size = Read24(at + 4) | _file[at + 7] << 24;
                var body = at + 8;
                if (size < 0 || size > _file.Length - body) size = _file.Length - body;
                if (IsTag(_file, at, "VP8X"))
                {
                    Width = Read24(body + 4) + 1;
                    Height = Read24(body + 7) + 1;
                }
                else if (IsTag(_file, at, "ANMF") && size >= 16)
                {
                    var frame = new Frame
                    {
                        X = Read24(body) * 2,
                        Y = Read24(body + 3) * 2,
                        Width = Read24(body + 6) + 1,
                        Height = Read24(body + 9) + 1,
                        Duration = Read24(body + 12),
                        Blends = (_file[body + 15] & 2) == 0,
                        Clears = (_file[body + 15] & 1) != 0
                    };
                    for (var inner = body + 16; inner + 8 <= body + size;)
                    {
                        var innerSize = Math.Min(Read24(inner + 4), body + size - inner - 8);
                        ReadPicture(frame, inner, innerSize);
                        inner += 8 + innerSize + (innerSize & 1);
                    }
                    if (frame.ColorEnd > 0 && frame.X + frame.Width <= Width && frame.Y + frame.Height <= Height)
                        _frames.Add(frame);
                }
                else ReadPicture(still, at, size);
                at = body + size + (size & 1);
            }
            if (_frames.Count > 0 || still.ColorEnd == 0) return;

            if (still.Lossless)
            {
                var bits = Read24(still.Color + 1) | _file[still.Color + 4] << 24;
                still.Width = (bits & 0x3fff) + 1;
                still.Height = (bits >> 14 & 0x3fff) + 1;
            }
            else
            {
                still.Width = (_file[still.Color + 6] | _file[still.Color + 7] << 8) & 0x3fff;
                still.Height = (_file[still.Color + 8] | _file[still.Color + 9] << 8) & 0x3fff;
            }
            Width = still.Width;
            Height = still.Height;
            _frames.Add(still);
        }

        private void ReadPicture(Frame frame, int at, int size)
        {
            var lossless = IsTag(_file, at, "VP8L");
            if (lossless || IsTag(_file, at, "VP8 "))
            {
                frame.Color = at + 8;
                frame.ColorEnd = at + 8 + size;
                frame.Lossless = lossless;
            }
            else if (IsTag(_file, at, "ALPH"))
            {
                frame.Alpha = at + 8;
                frame.AlphaEnd = at + 8 + size;
            }
        }

        // Draws the next picture onto Pixels and returns for how many milliseconds it stays.
        // After the last one the first follows. Throws InvalidOperationException on damaged data.
        public int ShowNext()
        {
            if (_next >= _frames.Count) _next = 0;
            if (_next == 0) Array.Clear(Pixels, 0, Pixels.Length);
            else if (_frames[_next - 1].Clears) Clear(_frames[_next - 1]);
            var frame = _frames[_next++];
            try
            {
                if (frame.Lossless)
                {
                    _lossless.Read(_file, frame.Color, frame.ColorEnd, frame.Width, frame.Height, true);
                    DrawLossless(frame);
                }
                else
                {
                    _lossy.Read(_file, frame.Color, frame.ColorEnd);
                    if (_lossy.Width != frame.Width || _lossy.Height != frame.Height)
                        throw new InvalidOperationException("size");
                    if (frame.Alpha >= 0) ReadAlpha(frame);
                    DrawLossy(frame);
                }
            }
            catch (IndexOutOfRangeException) { throw new InvalidOperationException("damaged"); }
            return frame.Duration;
        }

        private void Clear(Frame frame)
        {
            for (var y = 0; y < frame.Height; y++)
                Array.Clear(Pixels, ((frame.Y + y) * Width + frame.X) * 4, frame.Width * 4);
        }

        private void ReadAlpha(Frame frame)
        {
            int width = frame.Width, height = frame.Height;
            if (_alpha.Length < width * height) _alpha = new byte[width * height];
            var head = _file[frame.Alpha];
            if ((head & 3) == 1)
            {
                _lossless.Read(_file, frame.Alpha + 1, frame.AlphaEnd, width, height, false);
                var source = _lossless.Pixels;
                for (var i = 0; i < width * height; i++) _alpha[i] = (byte)(source[i] >> 8);
            }
            else Array.Copy(_file, frame.Alpha + 1, _alpha, 0, Math.Min(width * height, frame.AlphaEnd - frame.Alpha - 1));

            var filter = head >> 2 & 3;
            if (filter == 0) return;
            var a = _alpha;
            for (var x = 1; x < width; x++) a[x] += a[x - 1];
            for (var y = 1; y < height; y++)
            {
                var row = y * width;
                a[row] += a[row - width];
                if (filter == 1) for (var i = row + 1; i < row + width; i++) a[i] += a[i - 1];
                else if (filter == 2) for (var i = row + 1; i < row + width; i++) a[i] += a[i - width];
                else
                    for (var i = row + 1; i < row + width; i++)
                    {
                        var guess = a[i - 1] + a[i - width] - a[i - width - 1];
                        a[i] += (byte)(guess < 0 ? 0 : guess > 255 ? 255 : guess);
                    }
            }
        }

        private static int Clip(int value) { value >>= 6; return value < 0 ? 0 : value > 255 ? 255 : value; }

        private void DrawLossy(Frame frame)
        {
            byte[] luma = _lossy.Luma, blue = _lossy.Blue, red = _lossy.Red, to = Pixels, alpha = frame.Alpha >= 0 ? _alpha : null;
            for (var y = 0; y < frame.Height; y++)
            {
                var at = ((frame.Y + y) * Width + frame.X) * 4;
                var lumaAt = _lossy.LumaStart + y * _lossy.LumaStride;
                var colorAt = _lossy.ColorStart + (y >> 1) * _lossy.ColorStride;
                var alphaAt = y * frame.Width;
                for (var x = 0; x < frame.Width; x++, at += 4)
                {
                    var a = alpha == null ? 255 : alpha[alphaAt + x];
                    if (a == 0)
                    {
                        if (!frame.Blends) { to[at] = 0; to[at + 1] = 0; to[at + 2] = 0; to[at + 3] = 0; }
                        continue;
                    }
                    int u = blue[colorAt + (x >> 1)], v = red[colorAt + (x >> 1)], l = luma[lumaAt + x] * 19077 >> 8;
                    var r = Clip(l + (v * 26149 >> 8) - 14234);
                    var g = Clip(l - (u * 6419 >> 8) - (v * 13320 >> 8) + 8708);
                    var b = Clip(l + (u * 33050 >> 8) - 17685);
                    if (a == 255)
                    {
                        to[at] = (byte)b; to[at + 1] = (byte)g; to[at + 2] = (byte)r; to[at + 3] = 255;
                    }
                    else Mix(to, at, b, g, r, a, frame.Blends);
                }
            }
        }

        private void DrawLossless(Frame frame)
        {
            var from = _lossless.Pixels;
            for (var y = 0; y < frame.Height; y++)
            {
                var at = ((frame.Y + y) * Width + frame.X) * 4;
                for (var x = 0; x < frame.Width; x++, at += 4)
                {
                    var color = from[y * frame.Width + x];
                    var a = (int)(color >> 24);
                    if (a == 0 && frame.Blends) continue;
                    Mix(Pixels, at, (int)(color & 255), (int)(color >> 8 & 255), (int)(color >> 16 & 255), a, frame.Blends);
                }
            }
        }

        private static void Mix(byte[] to, int at, int b, int g, int r, int a, bool blends)
        {
            var rest = blends ? 255 - a : 0;
            to[at] = (byte)((b * a + to[at] * rest + 127) / 255);
            to[at + 1] = (byte)((g * a + to[at + 1] * rest + 127) / 255);
            to[at + 2] = (byte)((r * a + to[at + 2] * rest + 127) / 255);
            to[at + 3] = (byte)(a + (to[at + 3] * rest + 127) / 255);
        }
    }

    // One key frame of VP8, the lossy kind of WebP (RFC 6386).
    internal sealed class Vp8Picture
    {
        private static readonly byte[] CoefficientDefaults = Convert.FromBase64String(
            "gICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICA/Yj+/+TbgICAgIC9gfL/49X/24CAgGp+4/zW0f//gICAAWL4/+zi//+AgIC1he7+3e"
            + "r/moCAgE6GyvfGtP/bgICAAbn5//P/gICAgIC4lvf/7OCAgICAgE1u2P/s5oCAgICAAWX7//H/gICAgICqi/H87NH//4CAgCV0xPPk////gICA"
            + "Acz+//X/gICAgIDPoPr/7oCAgICAgGZn5//Tq4CAgICAAZj8//D/gICAgICxh/P/6uGAgICAgFCB0//C4ICAgICAAQH/gICAgICAgID2Af+AgI"
            + "CAgICAgP+AgICAgICAgICAxiPt38G7oqCRmz6DLcbdrLDcnfzdAUQvktCVp92i/9+AAZXx/93g//+AgIC4jer93tz/x4CAgFFjtfKwvvnK//+A"
            + "AYHo/dbF8sT//4BjedL6ycb/yoCAgBdbo/Kqu/fS//+AAcj2/+r/gICAgIBtsvH/5/X//4CAgCyCyf3NwP//gICAAYTv+9vR/6WAgIBeiOH72r"
            + "7//4CAgBZkrvW6of/HgICAAbb5/+jrgICAgIB8j/H/4+qAgICAgCNNtfvB0//NgICAAZ33/+zn//+AgIB5jev/4eP//4CAgC1jvPvD2f/ggICA"
            + "AQH7/9X/gICAgIDLAfj//4CAgICAgIkBsf/g/4CAgICA/Qn4+8/Q/8CAgICvDeDzwbn5xv//gEkRq92hs+yn/+qAAV/3/dS3//+AgIDvWvT609"
            + "H//4CAgJtNw/i8w///gICAARjv+9rb/82AgIDJM9v/xLqAgICAgEUuvu/J2v/kgICAAb/7//+AgICAgIDfpfn/1f+AgICAgI18+P//gICAgICA"
            + "ARD4//+AgICAgIC+JOb/7P+AgICAgJUB/4CAgICAgICAAeL/gICAgICAgID3wP+AgICAgICAgPCA/4CAgICAgICAAYb8//+AgICAgIDVPvr//4"
            + "CAgICAgDdd/4CAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAgICAyhjV67q/3KDwr/9+Jrboqbjkrv+7gD0uituXsvCq/9iA"
            + "AXDm+se/95///4CmbeT809f/roCAgCdNouistPWy//+AATTc9sbH+dz//4B8Sr/zt8H63f//gBhHgtuaqvO2//+AAbbh+dvw/+CAgICVluL82M"
            + "3/q4CAgBxsqvK3wv7f//+AAVHm/MzL/8CAgIB7ZtH3vMT/6YCAgBRfmfOkrf/LgICAAd74/9jVgICAgICor/b8683//4CAgC901//T1P//gICA"
            + "AXns/dTW//+AgICNVNX8ycr/24CAgCpQoPCiuf/NgICAAQH/gICAgICAgID0Af+AgICAgICAgO4B/4CAgICAgICA");
        private static readonly byte[] CoefficientUpdates = Convert.FromBase64String(
            "////////////////////////////////////////////sPb////////////f8fz///////////n9/f////////////T8///////////q/v7///"
            + "////////3///////////////b+///////////v/f7///////////7//v////////////j+///////////7//7/////////////////////////"
            + "//3+///////////7/v7///////////7//v////////////79//7////////6//7//v////////7///////////////////////////////////"
            + "//////////////////////2f/////////////h/PH9///+/////+r68fr9//3+//////7////////////f/v7//////////+79/v7/////////"
            + "//j+///////////5/v////////////////////////////3////////////3/v////////////////////////////3+///////////8//////"
            + "////////////////////////7+///////////9//////////////////////////////79///////////6//////////////7/////////////"
            + "////////////////////////////////////////////uvv6///////////q+/T+//////////v78/3+//7///////3+///////////s/f7///"
            + "////////v9/f7+//////////7+///////////+/v7///////////////////////////7////////////+/v////////////7/////////////"
            + "///////////////+//////////////////////////////////////////////////////////////////////////////////////////////"
            + "//////////////////////////////////////////////////////////////////+P/////////////6/vz+//////////j++f3/////////"
            + "//39///////////2/f3///////////z++/7+//////////78///////////4/v3///////////3//v7///////////v+///////////1+/7///"
            + "////////39/v////////////v9///////////8/f7////////////+//////////////z////////////5//7//////////////v//////////"
            + "///9///////////6///////////////////////////////////////////+////////////////////////////");
        private static readonly byte[] SubModes = Convert.FromBase64String(
            "53gwWXNxeJhwmLNAfqp2LkZfr0WPUFVSSJtnODoKq9q9EQ2YkEcKJqvVkCIachoRoyzDFQqteRhQwxo+LEBVqi43E4igIc5HPxQIcnLQDAniUS"
            + "gLYLZUHRAkhrdZiWJlaqWUSLtkgp1vIEtQQmanY0o+KOqAKTUJsvGNGghraE8MG9n/VxEHSisakkmmMRedQSZpoDM0H3OAV0RHLHIzD7oXLykO"
            + "bra3FRHCQi0ZZsW9FxIWWFiTliouLcTNK2G3dVUmI7M9JzXIVxoVK+irOCIzaHJmHV1NazYgGjMBUSsfJxxVqzqlWmJAIhZ0zhciK6ZJRBlqFk"
            + "CrJOFyIhMVZoS8EEx8PhJOX1U5MjAzwWUjn9dvWS5vPJQfrNvkFRJvcHFNVbP/JnhyKCoBxPXRChltZFAIK5oBMxpHWCsdjKbVJSuaPT8em0Mt"
            + "RAHRjk5OEP+AIsWrKSgFZtO3BAHdMzIRqNHAFxlSfWIqWGhVda9SX1Q1WYBkcWUtS097LzOAUasBOREFR2Y5NSkxcxUCCmb/phcGJiENeTlJGg"
            + "FVKQpDik1uWi9yZR0QClWAZcQaORIKZmbVIhQrdRQPJKOARAEaih8kqxumJizlQ1c6qVJzGjuzPztatDumXUmaKCgVdI/RIievOS4WGIABNhEl"
            + "Lw8QtyLfMS23LhEhtwZiDyC3QSBJcxyAF4DNKAMJczPAEgbfVyUJcztNQBUvaDcs2gk2NYLiQFpGzSgpFxo5NjlwuAUpJqbVHiIahZh0CiCGSy"
            + "AMM8D/oCszJxM13RpyIEn/HwlB6gIPAXZJWB8jQ2ZVN7pVOBUXbzvNLSXANyZGfElmASJiZj1HJSI1H/PARTxHJkl3HN4lRC2AIgEvC/WrPhET"
            + "RpJVNz5GSw8JCUD/uHcQJSslmmSjVaABPwlciBxAIMlVVgYcBUD/GfgBOAgRhIn/N3SAOg8UUoc5GnkopDIfiZqFGSPaM2csg4N7HwaeVihAh5"
            + "TgLbeAFhoRg/CaDgHRUwwNNsD/RC8cLRAVW0DeBwHFOBUnmzyKF2bVVRpVVYCAIJKrEgsHP5CrBAT2IxsKkq6rDBqAvlAjY7RQfjYtVX4vV7Az"
            + "KRQgZUuAi3aSdIBVOCkPsOxVJQk+kiQTHqv/YRsURx4Rd3b/ERKKZSY8ijdGKxqOii09PtsBUbxAICkUdZeOFBWjcBMMPcOAMAQY");
        private static readonly byte[] DcSteps = Convert.FromBase64String(
            "BAUGBwgJCgoLDA0ODxARERITFBQVFRYWFxcYGRkaGxwdHh8gISIjJCUlJicoKSorLC0uLi8wMTIzNDU2Nzg5Ojs8PT4/QEFCQ0RFRkdISUpLTE"
            + "xNTk9QUVJTVFVWV1hZW11fYGJkZWZoamxucHJ0dnp8foCChIaIioyPkZSXmp0=");
        private static readonly int[] AcSteps =
        {
            4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23,
            24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43,
            44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 60, 62, 64, 66, 68,
            70, 72, 74, 76, 78, 80, 82, 84, 86, 88, 90, 92, 94, 96, 98, 100, 102, 104, 106, 108,
            110, 112, 114, 116, 119, 122, 125, 128, 131, 134, 137, 140, 143, 146, 149, 152, 155, 158, 161, 164,
            167, 170, 173, 177, 181, 185, 189, 193, 197, 201, 205, 209, 213, 217, 221, 225, 229, 234, 239, 245,
            249, 254, 259, 264, 269, 274, 279, 284
        };
        private static readonly int[] Bands = { 0, 1, 2, 3, 6, 4, 5, 6, 6, 6, 6, 6, 6, 6, 6, 7, 0 };
        private static readonly int[] ZigZag = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
        private static readonly int[][] LargeBits =
        {
            new[] { 173, 148, 140 }, new[] { 176, 155, 140, 135 }, new[] { 180, 157, 141, 134, 130 },
            new[] { 254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129 }
        };

        private const int DC = 0, TM = 1, VE = 2, HE = 3, LD = 4, RD = 5, VR = 6, VL = 7, HD = 8, HU = 9;

        private sealed class BitReader
        {
            private byte[] _data;
            private int _at, _end, _range, _bits;
            private uint _value;

            public void Start(byte[] data, int at, int end)
            {
                _data = data;
                _at = at;
                _end = Math.Min(end, data.Length);
                _range = 254;
                _bits = -8;
                _value = 0;
            }

            public bool Bit(int chance)
            {
                if (_bits < 0)
                {
                    var next = _at < _end ? (uint)_data[_at] << 8 : 0;
                    if (_at + 1 < _end) next |= _data[_at + 1];
                    _at += 2;
                    _value = _value << 16 | next;
                    _bits += 16;
                }
                var range = _range;
                var split = range * chance >> 8;
                var bit = _value >> _bits > (uint)split;
                if (bit)
                {
                    range -= split;
                    _value -= (uint)(split + 1) << _bits;
                }
                else range = split + 1;
                while (range < 128) { range <<= 1; _bits--; }
                _range = range - 1;
                return bit;
            }

            public int Number(int bits)
            {
                var value = 0;
                while (bits-- > 0) value = value << 1 | (Bit(128) ? 1 : 0);
                return value;
            }

            public int OptionalSigned(int bits)
            {
                if (!Bit(128)) return 0;
                var value = Number(bits);
                return Bit(128) ? -value : value;
            }
        }

        private readonly BitReader _head = new BitReader();
        private readonly BitReader[] _parts = new BitReader[8];
        private readonly byte[] _chances = new byte[1056];
        private readonly int[] _steps = new int[4 * 6];
        private readonly int[] _coefficients = new int[400];
        private readonly int[] _temp = new int[16];
        private readonly int[] _right = new int[4];
        private readonly int[] _modes = new int[16];
        private readonly bool[] _filled = new bool[24];
        private int[] _topModes = new int[0];
        private byte[] _topFilled = new byte[0], _limits = new byte[0], _inner = new byte[0], _contrast = new byte[0], _inside = new byte[0];

        public int Width { get; private set; }
        public int Height { get; private set; }

        // The three planes have one more row above and one more column to the left.
        public byte[] Luma = new byte[0], Blue = new byte[0], Red = new byte[0];
        public int LumaStride, ColorStride, LumaStart, ColorStart;

        public Vp8Picture()
        {
            for (var i = 0; i < _parts.Length; i++) _parts[i] = new BitReader();
        }

        private static int Limit(int value, int max) { return value < 0 ? 0 : value > max ? max : value; }

        private static byte Pixel(int value) { return (byte)(value < 0 ? 0 : value > 255 ? 255 : value); }

        private static T[] Room<T>(T[] array, int length) { return array.Length >= length ? array : new T[length]; }

        private static void Fill(byte[] array, int at, int length, byte value)
        {
            for (var end = at + length; at < end; at++) array[at] = value;
        }

        public void Read(byte[] data, int at, int end)
        {
            if (end - at < 10 || (data[at] & 1) != 0 || data[at + 3] != 0x9d || data[at + 4] != 1 || data[at + 5] != 0x2a)
                throw new InvalidOperationException("no key frame");
            var headSize = (data[at] | data[at + 1] << 8 | data[at + 2] << 16) >> 5;
            Width = (data[at + 6] | data[at + 7] << 8) & 0x3fff;
            Height = (data[at + 8] | data[at + 9] << 8) & 0x3fff;
            if (Width == 0 || Height == 0 || Width * (long)Height > 4096 * 2048) throw new InvalidOperationException("size");
            at += 10;
            int columns = (Width + 15) >> 4, rows = (Height + 15) >> 4;
            var head = _head;
            head.Start(data, at, Math.Min(end, at + headSize));

            head.Number(2); // colour space and clamping
            bool segments = head.Bit(128), segmentMap = false, absolute = false;
            int[] segmentStep = new int[4], segmentFilter = new int[4], segmentChance = { 255, 255, 255 };
            if (segments)
            {
                segmentMap = head.Bit(128);
                if (head.Bit(128))
                {
                    absolute = head.Bit(128);
                    for (var i = 0; i < 4; i++) segmentStep[i] = head.OptionalSigned(7);
                    for (var i = 0; i < 4; i++) segmentFilter[i] = head.OptionalSigned(6);
                }
                if (segmentMap) for (var i = 0; i < 3; i++) if (head.Bit(128)) segmentChance[i] = head.Number(8);
            }
            var simple = head.Bit(128);
            int level = head.Number(6), sharpness = head.Number(3), wholeDelta = 0, splitDelta = 0;
            var useDeltas = head.Bit(128);
            if (useDeltas && head.Bit(128))
                for (var i = 0; i < 8; i++)
                {
                    var delta = head.OptionalSigned(6);
                    if (i == 0) wholeDelta = delta;
                    else if (i == 4) splitDelta = delta;
                }

            var partCount = 1 << head.Number(2);
            var sizes = at + headSize;
            var part = sizes + 3 * (partCount - 1);
            if (part > end) throw new InvalidOperationException("cut off");
            for (var i = 0; i < partCount; i++)
            {
                var size = i == partCount - 1 ? end - part
                    : data[sizes + 3 * i] | data[sizes + 3 * i + 1] << 8 | data[sizes + 3 * i + 2] << 16;
                _parts[i].Start(data, Math.Min(part, end), Math.Min(end, part + size));
                part = Math.Min(end, part + size);
            }

            ReadSteps(head, segments, absolute, segmentStep);
            head.Bit(128); // whether the chances stay for a next frame, which WebP does not have
            for (var i = 0; i < _chances.Length; i++)
                _chances[i] = head.Bit(CoefficientUpdates[i]) ? (byte)head.Number(8) : CoefficientDefaults[i];
            var skips = head.Bit(128);
            var skipChance = skips ? head.Number(8) : 0;

            Prepare(columns, rows);
            var leftModes = new int[4];
            var leftFilled = new byte[9];
            for (var row = 0; row < rows; row++)
            {
                var tokens = _parts[row & (partCount - 1)];
                Array.Clear(leftModes, 0, 4);
                Array.Clear(leftFilled, 0, 9);
                for (var column = 0; column < columns; column++)
                {
                    var segment = !segmentMap ? 0 : head.Bit(segmentChance[0])
                        ? (head.Bit(segmentChance[2]) ? 3 : 2) : (head.Bit(segmentChance[1]) ? 1 : 0);
                    var skip = skips && head.Bit(skipChance);
                    var split = !head.Bit(145);
                    var whole = DC;
                    if (split)
                    {
                        for (var y = 0; y < 4; y++)
                            for (var x = 0; x < 4; x++)
                            {
                                var mode = ReadSubMode(head, (_topModes[column * 4 + x] * 10 + leftModes[y]) * 9);
                                _modes[y * 4 + x] = _topModes[column * 4 + x] = leftModes[y] = mode;
                            }
                    }
                    else
                    {
                        whole = head.Bit(156) ? (head.Bit(128) ? TM : HE) : (head.Bit(163) ? VE : DC);
                        for (var i = 0; i < 4; i++) _topModes[column * 4 + i] = leftModes[i] = whole;
                    }
                    var color = !head.Bit(142) ? DC : !head.Bit(114) ? VE : head.Bit(183) ? TM : HE;

                    var any = false;
                    if (!skip) any = ReadCoefficients(tokens, column * 9, leftFilled, split, segment * 6);
                    else
                    {
                        // The ninth place speaks of second order blocks, which split macroblocks do not have.
                        var places = split ? 8 : 9;
                        Array.Clear(_topFilled, column * 9, places);
                        Array.Clear(leftFilled, 0, places);
                        Array.Clear(_filled, 0, _filled.Length);
                    }
                    Build(column, row, columns, split, whole, color);

                    var strength = segments ? segmentFilter[segment] + (absolute ? 0 : level) : level;
                    if (useDeltas) strength += wholeDelta + (split ? splitDelta : 0);
                    strength = Limit(strength, 63);
                    var inner = strength;
                    if (sharpness > 0) inner = Math.Min(inner >> (sharpness > 4 ? 2 : 1), 9 - sharpness);
                    if (inner < 1) inner = 1;
                    var block = row * columns + column;
                    _inner[block] = (byte)inner;
                    _limits[block] = (byte)(strength == 0 ? 0 : 2 * strength + inner);
                    _contrast[block] = (byte)(strength >= 40 ? 2 : strength >= 15 ? 1 : 0);
                    _inside[block] = (byte)(split || any ? 1 : 0);
                }
            }
            if (level > 0) Smooth(columns, rows, simple);
        }

        private void ReadSteps(BitReader head, bool segments, bool absolute, int[] segmentStep)
        {
            var step = head.Number(7);
            int lumaDc = head.OptionalSigned(4), secondDc = head.OptionalSigned(4), secondAc = head.OptionalSigned(4),
                colorDc = head.OptionalSigned(4), colorAc = head.OptionalSigned(4);
            for (var i = 0; i < 4; i++)
            {
                var q = segments ? (absolute ? 0 : step) + segmentStep[i] : step;
                _steps[i * 6] = DcSteps[Limit(q + lumaDc, 127)];
                _steps[i * 6 + 1] = AcSteps[Limit(q, 127)];
                _steps[i * 6 + 2] = DcSteps[Limit(q + secondDc, 127)] * 2;
                _steps[i * 6 + 3] = Math.Max(8, AcSteps[Limit(q + secondAc, 127)] * 155 / 100);
                _steps[i * 6 + 4] = DcSteps[Limit(q + colorDc, 117)];
                _steps[i * 6 + 5] = AcSteps[Limit(q + colorAc, 127)];
            }
        }

        private void Prepare(int columns, int rows)
        {
            LumaStride = columns * 16 + 1;
            ColorStride = columns * 8 + 1;
            LumaStart = LumaStride + 1;
            ColorStart = ColorStride + 1;
            Luma = Room(Luma, LumaStride * (rows * 16 + 1));
            Blue = Room(Blue, ColorStride * (rows * 8 + 1));
            Red = Room(Red, ColorStride * (rows * 8 + 1));
            Fill(Luma, 0, LumaStride, 127);
            Fill(Blue, 0, ColorStride, 127);
            Fill(Red, 0, ColorStride, 127);
            for (var y = 1; y <= rows * 16; y++) Luma[y * LumaStride] = 129;
            for (var y = 1; y <= rows * 8; y++) Blue[y * ColorStride] = Red[y * ColorStride] = 129;
            _topModes = Room(_topModes, columns * 4);
            _topFilled = Room(_topFilled, columns * 9);
            Array.Clear(_topModes, 0, _topModes.Length);
            Array.Clear(_topFilled, 0, _topFilled.Length);
            _limits = Room(_limits, columns * rows);
            _inner = Room(_inner, columns * rows);
            _contrast = Room(_contrast, columns * rows);
            _inside = Room(_inside, columns * rows);
        }

        private static int ReadSubMode(BitReader head, int at)
        {
            var p = SubModes;
            if (!head.Bit(p[at])) return DC;
            if (!head.Bit(p[at + 1])) return TM;
            if (!head.Bit(p[at + 2])) return VE;
            if (!head.Bit(p[at + 3])) return !head.Bit(p[at + 4]) ? HE : !head.Bit(p[at + 5]) ? RD : VR;
            return !head.Bit(p[at + 6]) ? LD : !head.Bit(p[at + 7]) ? VL : !head.Bit(p[at + 8]) ? HD : HU;
        }

        // _topFilled and left hold, per macroblock, 4 places of luma, 2 of each colour and the second order block.
        private bool ReadCoefficients(BitReader tokens, int top, byte[] left, bool split, int steps)
        {
            Array.Clear(_coefficients, 0, _coefficients.Length);
            var any = false;
            int first = 0, kind = 3;
            if (!split)
            {
                var end = ReadBlock(tokens, 1, _topFilled[top + 8] + left[8], 0, 384, steps + 2);
                _topFilled[top + 8] = left[8] = (byte)(end > 0 ? 1 : 0);
                if (end > 0) SpreadSecondOrder();
                first = 1;
                kind = 0;
            }
            for (var y = 0; y < 4; y++)
                for (var x = 0; x < 4; x++)
                {
                    var block = y * 4 + x;
                    var end = ReadBlock(tokens, kind, _topFilled[top + x] + left[y], first, block * 16, steps);
                    _topFilled[top + x] = left[y] = (byte)(end > first ? 1 : 0);
                    any |= _filled[block] = end > 1 || _coefficients[block * 16] != 0;
                }
            for (var plane = 0; plane < 2; plane++)
                for (var y = 0; y < 2; y++)
                    for (var x = 0; x < 2; x++)
                    {
                        var block = 16 + plane * 4 + y * 2 + x;
                        int t = top + 4 + plane * 2 + x, l = 4 + plane * 2 + y;
                        var end = ReadBlock(tokens, 2, _topFilled[t] + left[l], 0, block * 16, steps + 4);
                        _topFilled[t] = left[l] = (byte)(end > 0 ? 1 : 0);
                        any |= _filled[block] = end > 1 || _coefficients[block * 16] != 0;
                    }
            return any;
        }

        // Returns the place after the last coefficient.
        private int ReadBlock(BitReader tokens, int kind, int around, int n, int to, int steps)
        {
            kind *= 264;
            var chances = _chances;
            var p = kind + Bands[n] * 33 + around * 11;
            for (; n < 16; n++)
            {
                if (!tokens.Bit(chances[p])) return n;
                while (!tokens.Bit(chances[p + 1]))
                {
                    if (++n == 16) return 16;
                    p = kind + Bands[n] * 33;
                }
                var next = kind + Bands[n + 1] * 33;
                int value;
                if (!tokens.Bit(chances[p + 2])) { value = 1; next += 11; }
                else { value = ReadLarge(tokens, p); next += 22; }
                p = next;
                _coefficients[to + ZigZag[n]] = (tokens.Bit(128) ? -value : value) * _steps[n > 0 ? steps + 1 : steps];
            }
            return 16;
        }

        private int ReadLarge(BitReader tokens, int p)
        {
            var chances = _chances;
            if (!tokens.Bit(chances[p + 3]))
                return !tokens.Bit(chances[p + 4]) ? 2 : tokens.Bit(chances[p + 5]) ? 4 : 3;
            if (!tokens.Bit(chances[p + 6]))
            {
                if (!tokens.Bit(chances[p + 7])) return tokens.Bit(159) ? 6 : 5;
                var small = tokens.Bit(165) ? 9 : 7;
                return tokens.Bit(145) ? small + 1 : small;
            }
            var kind = tokens.Bit(chances[p + 8]) ? (tokens.Bit(chances[p + 10]) ? 3 : 2) : (tokens.Bit(chances[p + 9]) ? 1 : 0);
            var value = 0;
            foreach (var chance in LargeBits[kind]) value = value << 1 | (tokens.Bit(chance) ? 1 : 0);
            return value + 3 + (8 << kind);
        }

        private void SpreadSecondOrder()
        {
            var c = _coefficients;
            var t = _temp;
            for (var i = 0; i < 4; i++)
            {
                int a = c[384 + i] + c[396 + i], b = c[388 + i] + c[392 + i], d = c[388 + i] - c[392 + i], e = c[384 + i] - c[396 + i];
                t[i] = a + b;
                t[8 + i] = a - b;
                t[4 + i] = e + d;
                t[12 + i] = e - d;
            }
            for (var i = 0; i < 4; i++)
            {
                var start = t[i * 4] + 3;
                int a = start + t[i * 4 + 3], b = t[i * 4 + 1] + t[i * 4 + 2], d = t[i * 4 + 1] - t[i * 4 + 2], e = start - t[i * 4 + 3];
                c[i * 64] = a + b >> 3;
                c[i * 64 + 16] = e + d >> 3;
                c[i * 64 + 32] = a - b >> 3;
                c[i * 64 + 48] = e - d >> 3;
            }
        }

        private void AddRest(byte[] to, int at, int stride, int block)
        {
            if (!_filled[block]) return;
            var c = _coefficients;
            var t = _temp;
            var from = block * 16;
            for (var i = 0; i < 4; i++)
            {
                int c0 = c[from + i], c1 = c[from + 4 + i], c2 = c[from + 8 + i], c3 = c[from + 12 + i];
                int a = c0 + c2, b = c0 - c2;
                var d = (c1 * 35468 >> 16) - (c3 * 20091 >> 16) - c3;
                var e = (c1 * 20091 >> 16) + c1 + (c3 * 35468 >> 16);
                t[i * 4] = a + e;
                t[i * 4 + 1] = b + d;
                t[i * 4 + 2] = b - d;
                t[i * 4 + 3] = a - e;
            }
            for (var i = 0; i < 4; i++, at += stride)
            {
                int c0 = t[i] + 4, c1 = t[4 + i], c2 = t[8 + i], c3 = t[12 + i];
                int a = c0 + c2, b = c0 - c2;
                var d = (c1 * 35468 >> 16) - (c3 * 20091 >> 16) - c3;
                var e = (c1 * 20091 >> 16) + c1 + (c3 * 35468 >> 16);
                to[at] = Pixel(to[at] + (a + e >> 3));
                to[at + 1] = Pixel(to[at + 1] + (b + d >> 3));
                to[at + 2] = Pixel(to[at + 2] + (b - d >> 3));
                to[at + 3] = Pixel(to[at + 3] + (a - e >> 3));
            }
        }

        private void Build(int column, int row, int columns, bool split, int whole, int color)
        {
            var at = LumaStart + row * 16 * LumaStride + column * 16;
            if (!split)
            {
                Guess(Luma, at, LumaStride, 16, whole, column > 0, row > 0);
                for (var i = 0; i < 16; i++) AddRest(Luma, at + (i >> 2) * 4 * LumaStride + (i & 3) * 4, LumaStride, i);
            }
            else
            {
                // What lies to the right above the macroblock serves all four rows of its last column.
                var above = at - LumaStride;
                for (var i = 0; i < 4; i++)
                    _right[i] = row == 0 ? 127 : column == columns - 1 ? Luma[above + 15] : Luma[above + 16 + i];
                for (var i = 0; i < 16; i++)
                {
                    var to = at + (i >> 2) * 4 * LumaStride + (i & 3) * 4;
                    GuessSmall(Luma, to, LumaStride, _modes[i], (i & 3) == 3);
                    AddRest(Luma, to, LumaStride, i);
                }
            }

            at = ColorStart + row * 8 * ColorStride + column * 8;
            Guess(Blue, at, ColorStride, 8, color, column > 0, row > 0);
            Guess(Red, at, ColorStride, 8, color, column > 0, row > 0);
            for (var i = 0; i < 4; i++)
            {
                var to = at + (i >> 1) * 4 * ColorStride + (i & 1) * 4;
                AddRest(Blue, to, ColorStride, 16 + i);
                AddRest(Red, to, ColorStride, 20 + i);
            }
        }

        private static void Guess(byte[] p, int at, int stride, int size, int mode, bool hasLeft, bool hasTop)
        {
            var top = at - stride;
            if (mode == TM)
            {
                var corner = p[top - 1];
                for (var y = 0; y < size; y++, at += stride)
                {
                    var left = p[at - 1] - corner;
                    for (var x = 0; x < size; x++) p[at + x] = Pixel(left + p[top + x]);
                }
            }
            else if (mode == VE)
                for (var y = 0; y < size; y++) Array.Copy(p, top, p, at + y * stride, size);
            else if (mode == HE)
                for (var y = 0; y < size; y++, at += stride) Fill(p, at, size, p[at - 1]);
            else
            {
                int sum = 0, count = 0;
                if (hasTop) { for (var i = 0; i < size; i++) sum += p[top + i]; count += size; }
                if (hasLeft) { for (var i = 0; i < size; i++) sum += p[at + i * stride - 1]; count += size; }
                var value = (byte)(count == 0 ? 128 : (sum + count / 2) / count);
                for (var y = 0; y < size; y++) Fill(p, at + y * stride, size, value);
            }
        }

        private static byte Mean(int a, int b) { return (byte)(a + b + 1 >> 1); }

        private static byte Mean(int a, int b, int c) { return (byte)(a + 2 * b + c + 2 >> 2); }

        private void GuessSmall(byte[] p, int at, int s, int mode, bool last)
        {
            var top = at - s;
            int X = p[top - 1], A = p[top], B = p[top + 1], C = p[top + 2], D = p[top + 3];
            int I = p[at - 1], J = p[at + s - 1], K = p[at + 2 * s - 1], L = p[at + 3 * s - 1];
            int r1 = at + s, r2 = r1 + s, r3 = r2 + s;
            int E = 0, F = 0, G = 0, H = 0;
            if (mode == VE || mode == LD || mode == VL)
            {
                if (last) { E = _right[0]; F = _right[1]; G = _right[2]; H = _right[3]; }
                else { E = p[top + 4]; F = p[top + 5]; G = p[top + 6]; H = p[top + 7]; }
            }
            switch (mode)
            {
                case DC:
                    var mean = (byte)(A + B + C + D + I + J + K + L + 4 >> 3);
                    for (var y = 0; y < 4; y++) Fill(p, at + y * s, 4, mean);
                    break;
                case TM:
                    for (var y = 0; y < 4; y++, at += s)
                    {
                        var left = p[at - 1] - X;
                        p[at] = Pixel(left + A);
                        p[at + 1] = Pixel(left + B);
                        p[at + 2] = Pixel(left + C);
                        p[at + 3] = Pixel(left + D);
                    }
                    break;
                case VE:
                    p[at] = p[r1] = p[r2] = p[r3] = Mean(X, A, B);
                    p[at + 1] = p[r1 + 1] = p[r2 + 1] = p[r3 + 1] = Mean(A, B, C);
                    p[at + 2] = p[r1 + 2] = p[r2 + 2] = p[r3 + 2] = Mean(B, C, D);
                    p[at + 3] = p[r1 + 3] = p[r2 + 3] = p[r3 + 3] = Mean(C, D, E);
                    break;
                case HE:
                    Fill(p, at, 4, Mean(X, I, J));
                    Fill(p, r1, 4, Mean(I, J, K));
                    Fill(p, r2, 4, Mean(J, K, L));
                    Fill(p, r3, 4, Mean(K, L, L));
                    break;
                case LD:
                    p[at] = Mean(A, B, C);
                    p[at + 1] = p[r1] = Mean(B, C, D);
                    p[at + 2] = p[r1 + 1] = p[r2] = Mean(C, D, E);
                    p[at + 3] = p[r1 + 2] = p[r2 + 1] = p[r3] = Mean(D, E, F);
                    p[r1 + 3] = p[r2 + 2] = p[r3 + 1] = Mean(E, F, G);
                    p[r2 + 3] = p[r3 + 2] = Mean(F, G, H);
                    p[r3 + 3] = Mean(G, H, H);
                    break;
                case RD:
                    p[r3] = Mean(J, K, L);
                    p[r3 + 1] = p[r2] = Mean(I, J, K);
                    p[r3 + 2] = p[r2 + 1] = p[r1] = Mean(X, I, J);
                    p[r3 + 3] = p[r2 + 2] = p[r1 + 1] = p[at] = Mean(A, X, I);
                    p[r2 + 3] = p[r1 + 2] = p[at + 1] = Mean(B, A, X);
                    p[r1 + 3] = p[at + 2] = Mean(C, B, A);
                    p[at + 3] = Mean(D, C, B);
                    break;
                case VR:
                    p[at] = p[r2 + 1] = Mean(X, A);
                    p[at + 1] = p[r2 + 2] = Mean(A, B);
                    p[at + 2] = p[r2 + 3] = Mean(B, C);
                    p[at + 3] = Mean(C, D);
                    p[r3] = Mean(K, J, I);
                    p[r2] = Mean(J, I, X);
                    p[r1] = p[r3 + 1] = Mean(I, X, A);
                    p[r1 + 1] = p[r3 + 2] = Mean(X, A, B);
                    p[r1 + 2] = p[r3 + 3] = Mean(A, B, C);
                    p[r1 + 3] = Mean(B, C, D);
                    break;
                case VL:
                    p[at] = Mean(A, B);
                    p[at + 1] = p[r2] = Mean(B, C);
                    p[at + 2] = p[r2 + 1] = Mean(C, D);
                    p[at + 3] = p[r2 + 2] = Mean(D, E);
                    p[r1] = Mean(A, B, C);
                    p[r1 + 1] = p[r3] = Mean(B, C, D);
                    p[r1 + 2] = p[r3 + 1] = Mean(C, D, E);
                    p[r1 + 3] = p[r3 + 2] = Mean(D, E, F);
                    p[r2 + 3] = Mean(E, F, G);
                    p[r3 + 3] = Mean(F, G, H);
                    break;
                case HD:
                    p[at] = p[r1 + 2] = Mean(I, X);
                    p[r1] = p[r2 + 2] = Mean(J, I);
                    p[r2] = p[r3 + 2] = Mean(K, J);
                    p[r3] = Mean(L, K);
                    p[at + 3] = Mean(A, B, C);
                    p[at + 2] = Mean(X, A, B);
                    p[at + 1] = p[r1 + 3] = Mean(I, X, A);
                    p[r1 + 1] = p[r2 + 3] = Mean(J, I, X);
                    p[r2 + 1] = p[r3 + 3] = Mean(K, J, I);
                    p[r3 + 1] = Mean(L, K, J);
                    break;
                default:
                    p[at] = Mean(I, J);
                    p[at + 2] = p[r1] = Mean(J, K);
                    p[r1 + 2] = p[r2] = Mean(K, L);
                    p[at + 1] = Mean(I, J, K);
                    p[at + 3] = p[r1 + 1] = Mean(J, K, L);
                    p[r1 + 3] = p[r2 + 1] = Mean(K, L, L);
                    p[r2 + 2] = p[r2 + 3] = p[r3] = p[r3 + 1] = p[r3 + 2] = p[r3 + 3] = (byte)L;
                    break;
            }
        }

        // Softens the borders of the blocks, once the whole picture is there.
        private void Smooth(int columns, int rows, bool simple)
        {
            int s = LumaStride, c = ColorStride;
            for (var row = 0; row < rows; row++)
                for (var column = 0; column < columns; column++)
                {
                    var block = row * columns + column;
                    int limit = _limits[block], inner = _inner[block], contrast = _contrast[block];
                    if (limit == 0) continue;
                    var inside = _inside[block] != 0;
                    var at = LumaStart + row * 16 * s + column * 16;
                    if (simple)
                    {
                        if (column > 0) SmoothSimple(Luma, at, 1, s, limit + 4);
                        if (inside) for (var i = 4; i < 16; i += 4) SmoothSimple(Luma, at + i, 1, s, limit);
                        if (row > 0) SmoothSimple(Luma, at, s, 1, limit + 4);
                        if (inside) for (var i = 4; i < 16; i += 4) SmoothSimple(Luma, at + i * s, s, 1, limit);
                        continue;
                    }
                    var colorAt = ColorStart + row * 8 * c + column * 8;
                    if (column > 0)
                    {
                        SmoothEdge(Luma, at, 1, s, 16, limit + 4, inner, contrast, true);
                        SmoothEdge(Blue, colorAt, 1, c, 8, limit + 4, inner, contrast, true);
                        SmoothEdge(Red, colorAt, 1, c, 8, limit + 4, inner, contrast, true);
                    }
                    if (inside)
                    {
                        for (var i = 4; i < 16; i += 4) SmoothEdge(Luma, at + i, 1, s, 16, limit, inner, contrast, false);
                        SmoothEdge(Blue, colorAt + 4, 1, c, 8, limit, inner, contrast, false);
                        SmoothEdge(Red, colorAt + 4, 1, c, 8, limit, inner, contrast, false);
                    }
                    if (row > 0)
                    {
                        SmoothEdge(Luma, at, s, 1, 16, limit + 4, inner, contrast, true);
                        SmoothEdge(Blue, colorAt, c, 1, 8, limit + 4, inner, contrast, true);
                        SmoothEdge(Red, colorAt, c, 1, 8, limit + 4, inner, contrast, true);
                    }
                    if (inside)
                    {
                        for (var i = 4; i < 16; i += 4) SmoothEdge(Luma, at + i * s, s, 1, 16, limit, inner, contrast, false);
                        SmoothEdge(Blue, colorAt + 4 * c, c, 1, 8, limit, inner, contrast, false);
                        SmoothEdge(Red, colorAt + 4 * c, c, 1, 8, limit, inner, contrast, false);
                    }
                }
        }

        private static int Distance(int a, int b) { return a > b ? a - b : b - a; }

        private static int Small(int value) { return value < -128 ? -128 : value > 127 ? 127 : value; }

        private static int Tiny(int value) { return value < -16 ? -16 : value > 15 ? 15 : value; }

        private static void SmoothTwo(byte[] p, int at, int across, int p1, int p0, int q0, int q1)
        {
            var a = 3 * (q0 - p0) + Small(p1 - q1);
            p[at - across] = Pixel(p0 + Tiny(a + 3 >> 3));
            p[at] = Pixel(q0 - Tiny(a + 4 >> 3));
        }

        private static void SmoothSimple(byte[] p, int at, int across, int along, int limit)
        {
            limit = 2 * limit + 1;
            for (var i = 0; i < 16; i++, at += along)
            {
                int p1 = p[at - 2 * across], p0 = p[at - across], q0 = p[at], q1 = p[at + across];
                if (4 * Distance(p0, q0) + Distance(p1, q1) <= limit) SmoothTwo(p, at, across, p1, p0, q0, q1);
            }
        }

        private static void SmoothEdge(byte[] p, int at, int across, int along, int length, int limit, int inner, int contrast, bool outer)
        {
            limit = 2 * limit + 1;
            for (; length > 0; length--, at += along)
            {
                int p1 = p[at - 2 * across], p0 = p[at - across], q0 = p[at], q1 = p[at + across];
                if (4 * Distance(p0, q0) + Distance(p1, q1) > limit) continue;
                int p2 = p[at - 3 * across], q2 = p[at + 2 * across];
                int stepP = Distance(p1, p0), stepQ = Distance(q1, q0);
                if (stepP > inner || stepQ > inner || Distance(p2, p1) > inner || Distance(q2, q1) > inner
                    || Distance(p[at - 4 * across], p2) > inner || Distance(p[at + 3 * across], q2) > inner) continue;
                if (stepP > contrast || stepQ > contrast) SmoothTwo(p, at, across, p1, p0, q0, q1);
                else if (outer)
                {
                    var a = Small(3 * (q0 - p0) + Small(p1 - q1));
                    int a1 = 27 * a + 63 >> 7, a2 = 18 * a + 63 >> 7, a3 = 9 * a + 63 >> 7;
                    p[at - 3 * across] = Pixel(p2 + a3);
                    p[at - 2 * across] = Pixel(p1 + a2);
                    p[at - across] = Pixel(p0 + a1);
                    p[at] = Pixel(q0 - a1);
                    p[at + across] = Pixel(q1 - a2);
                    p[at + 2 * across] = Pixel(q2 - a3);
                }
                else
                {
                    var a = 3 * (q0 - p0);
                    var up = Tiny(a + 4 >> 3);
                    var rest = up + 1 >> 1;
                    p[at - 2 * across] = Pixel(p1 + rest);
                    p[at - across] = Pixel(p0 + Tiny(a + 3 >> 3));
                    p[at] = Pixel(q0 - up);
                    p[at + across] = Pixel(q1 - rest);
                }
            }
        }
    }

    // VP8L, the lossless kind of WebP, which also carries the transparency of the lossy kind.
    internal sealed class Vp8LPicture
    {
        // Distances to the pixels nearby, as pairs of columns to the left and rows up.
        private static readonly byte[] Nearby = Convert.FromBase64String(
            "AAEBAAEB/wEAAgIAAQL/AgIB/gECAv4CAAMDAAED/wMDAf0BAgP+AwMC/QIABAQAAQT/BAQB/AEDA/0DAgT+BAQC/AIABQME/QQEA/wDBQABBf"
            + "8FBQH7AQIF/gUFAvsCBAT8BAMF/QUFA/sDAAYGAAEG/wYGAfoBAgb+BgYC+gIEBfwFBQT7BAMG/QYGA/oDAAcHAAEH/wcFBfsFBwH5AQQG/AYG"
            + "BPoEAgf+BwcC+QIDB/0HBwP5AwUG+wYGBfoFCAAEB/wHBwT5BAgBCAIGBvoGCAMFB/sHBwX5BQgEBgf6BwcG+QYIBQcH+QcIBggH");
        private static readonly int[] LengthOrder = { 17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

        // A prefix code: short words through a table, longer ones bit by bit.
        private sealed class Code
        {
            private const int TableBits = 8;
            private readonly short[] _table = new short[1 << TableBits]; // symbol * 16 + length, 0 = longer
            private readonly int[] _count = new int[16];
            private readonly int[] _place = new int[16];
            private int[] _symbols = new int[0];
            private int _only = -1;

            public void Single(int symbol) { _only = symbol; }

            public void Build(int[] lengths, int count)
            {
                _only = -1;
                Array.Clear(_table, 0, _table.Length);
                Array.Clear(_count, 0, 16);
                var used = 0;
                var last = 0;
                for (var i = 0; i < count; i++)
                    if (lengths[i] > 0) { _count[lengths[i]]++; used++; last = i; }
                if (used == 0) throw new InvalidOperationException("empty code");
                if (used == 1) { _only = last; return; }

                _place[1] = 0;
                for (var i = 1; i < 15; i++) _place[i + 1] = _place[i] + _count[i];
                if (_symbols.Length < used) _symbols = new int[used];
                for (var i = 0; i < count; i++) if (lengths[i] > 0) _symbols[_place[lengths[i]]++] = i;

                int word = 0, index = 0;
                for (var length = 1; length <= TableBits; length++, word <<= 1)
                    for (var i = 0; i < _count[length]; i++, word++, index++)
                    {
                        if (word >= 1 << length) throw new InvalidOperationException("bad code");
                        var reversed = 0;
                        for (var bit = 0; bit < length; bit++) if ((word >> bit & 1) != 0) reversed |= 1 << length - 1 - bit;
                        for (; reversed < _table.Length; reversed += 1 << length)
                            _table[reversed] = (short)(_symbols[index] << 4 | length);
                    }
            }

            public int Read(Vp8LPicture from)
            {
                if (_only >= 0) return _only;
                var bits = from.Peek();
                int entry = _table[bits & (1 << TableBits) - 1];
                if (entry != 0)
                {
                    from.Skip(entry & 15);
                    return entry >> 4;
                }
                int word = 0, first = 0, index = 0;
                for (var length = 1; length <= 15; length++)
                {
                    word |= (int)(bits >> length - 1 & 1);
                    var count = _count[length];
                    if (word - count < first)
                    {
                        from.Skip(length);
                        return _symbols[index + word - first];
                    }
                    index += count;
                    first = first + count << 1;
                    word <<= 1;
                }
                throw new InvalidOperationException("bad word");
            }
        }

        private struct Change
        {
            public int Kind, Bits, Width;
            public uint[] Data;
        }

        private readonly int[] _lengths = new int[280 + 2048];
        private readonly int[] _lengthLengths = new int[19];
        private readonly Code _lengthCode = new Code();
        private readonly List<Code> _codes = new List<Code>();
        private byte[] _data;
        private int _at, _end, _free;
        private ulong _bits;

        public uint[] Pixels = new uint[0];

        // Without a head the picture is the green channel of a transparency chunk.
        public void Read(byte[] data, int at, int end, int width, int height, bool head)
        {
            if (width * (long)height > 4096 * 2048) throw new InvalidOperationException("size");
            _data = data;
            _at = at;
            _end = Math.Min(end, data.Length);
            _bits = 0;
            _free = 64;
            if (head)
            {
                if (Number(8) != 0x2f || Number(14) + 1 != width || Number(14) + 1 != height)
                    throw new InvalidOperationException("no lossless picture");
                Number(4);
            }

            var changes = new List<Change>();
            var columns = width;
            while (Number(1) == 1)
            {
                var change = new Change { Kind = Number(2), Width = columns };
                if (changes.Count >= 4) throw new InvalidOperationException("changes");
                if (change.Kind < 2)
                {
                    change.Bits = Number(3) + 2;
                    var across = Parts(columns, change.Bits);
                    change.Data = new uint[across * Parts(height, change.Bits)];
                    ReadImage(change.Data, across, change.Data.Length / across, false);
                }
                else if (change.Kind == 3)
                {
                    var count = Number(8) + 1;
                    change.Bits = count > 16 ? 0 : count > 4 ? 1 : count > 2 ? 2 : 3;
                    change.Data = new uint[256];
                    ReadImage(change.Data, count, 1, false);
                    for (var i = 1; i < count; i++) change.Data[i] = Sum(change.Data[i], change.Data[i - 1]);
                    columns = Parts(columns, change.Bits);
                }
                changes.Add(change);
            }

            if (Pixels.Length < width * height) Pixels = new uint[width * height];
            ReadImage(Pixels, columns, height, true);
            for (var i = changes.Count - 1; i >= 0; i--)
            {
                var change = changes[i];
                if (change.Kind == 0) UndoGuess(change, height);
                else if (change.Kind == 1) UndoColors(change, height);
                else if (change.Kind == 2) UndoGreen(change.Width * height);
                else UndoPalette(change, height);
            }
        }

        private static int Parts(int size, int bits) { return size + (1 << bits) - 1 >> bits; }

        private void Load()
        {
            while (_free >= 8)
            {
                if (_at < _end) _bits |= (ulong)_data[_at] << 64 - _free;
                else if (_at > _end + 16) throw new InvalidOperationException("cut off");
                _at++;
                _free -= 8;
            }
        }

        private uint Peek()
        {
            if (_free > 32) Load();
            return (uint)_bits;
        }

        private void Skip(int count)
        {
            _bits >>= count;
            _free += count;
        }

        private int Number(int count)
        {
            var value = (int)(Peek() & (1u << count) - 1);
            Skip(count);
            return value;
        }

        private void ReadCode(Code code, int size)
        {
            if (Number(1) == 1)
            {
                var two = Number(1) == 1;
                var first = Number(Number(1) == 0 ? 1 : 8);
                if (!two) { code.Single(first); return; }
                var second = Number(8);
                if (first == second || first >= size || second >= size) throw new InvalidOperationException("bad pair");
                Array.Clear(_lengths, 0, size);
                _lengths[first] = _lengths[second] = 1;
                code.Build(_lengths, size);
                return;
            }

            Array.Clear(_lengthLengths, 0, 19);
            var given = Number(4) + 4;
            for (var i = 0; i < given; i++) _lengthLengths[LengthOrder[i]] = Number(3);
            _lengthCode.Build(_lengthLengths, 19);
            var left = size;
            if (Number(1) == 1) left = 2 + Number(2 + 2 * Number(3));
            Array.Clear(_lengths, 0, size);
            var previous = 8;
            for (var i = 0; i < size && left-- > 0;)
            {
                var length = _lengthCode.Read(this);
                if (length < 16)
                {
                    _lengths[i++] = length;
                    if (length != 0) previous = length;
                    continue;
                }
                var repeat = length == 16 ? 3 + Number(2) : length == 17 ? 3 + Number(3) : 11 + Number(7);
                if (i + repeat > size) throw new InvalidOperationException("too many lengths");
                for (; repeat > 0; repeat--) _lengths[i++] = length == 16 ? previous : 0;
            }
            code.Build(_lengths, size);
        }

        private int ReadSpan(int symbol)
        {
            if (symbol < 4) return symbol + 1;
            var extra = symbol - 2 >> 1;
            return (2 + (symbol & 1) << extra) + Number(extra) + 1;
        }

        private void ReadImage(uint[] to, int width, int height, bool main)
        {
            uint[] cache = null;
            var cacheBits = 0;
            if (Number(1) == 1)
            {
                cacheBits = Number(4);
                if (cacheBits < 1 || cacheBits > 11) throw new InvalidOperationException("cache");
                cache = new uint[1 << cacheBits];
            }
            uint[] groups = null;
            int groupBits = 0, groupColumns = 0, groupCount = 1;
            if (main && Number(1) == 1)
            {
                groupBits = Number(3) + 2;
                groupColumns = Parts(width, groupBits);
                groups = new uint[groupColumns * Parts(height, groupBits)];
                ReadImage(groups, groupColumns, groups.Length / groupColumns, false);
                for (var i = 0; i < groups.Length; i++)
                {
                    groups[i] = groups[i] >> 8 & 0xffff;
                    if (groups[i] >= groupCount) groupCount = (int)groups[i] + 1;
                }
            }
            while (_codes.Count < groupCount * 5) _codes.Add(new Code());
            for (var i = 0; i < groupCount * 5; i++)
                ReadCode(_codes[i], i % 5 == 0 ? 280 + (cache == null ? 0 : cache.Length) : i % 5 == 4 ? 40 : 256);

            Code greens = _codes[0], reds = _codes[1], blues = _codes[2], alphas = _codes[3], distances = _codes[4];
            int total = width * height, x = 0, y = 0, mask = groups == null ? -1 : (1 << groupBits) - 1;
            for (var at = 0; at < total;)
            {
                if (groups != null && (x & mask) == 0)
                {
                    var group = (int)groups[(y >> groupBits) * groupColumns + (x >> groupBits)] * 5;
                    greens = _codes[group];
                    reds = _codes[group + 1];
                    blues = _codes[group + 2];
                    alphas = _codes[group + 3];
                    distances = _codes[group + 4];
                }
                var green = greens.Read(this);
                if (green >= 256 && green < 280)
                {
                    var length = ReadSpan(green - 256);
                    var distance = ReadSpan(distances.Read(this));
                    if (distance > 120) distance -= 120;
                    else
                    {
                        distance = (sbyte)Nearby[distance * 2 - 2] + (sbyte)Nearby[distance * 2 - 1] * width;
                        if (distance < 1) distance = 1;
                    }
                    if (distance > at || length > total - at) throw new InvalidOperationException("copy");
                    for (var end = at + length; at < end; at++)
                    {
                        to[at] = to[at - distance];
                        if (cache != null) cache[0x1e35a7bd * to[at] >> 32 - cacheBits] = to[at];
                    }
                    x += length;
                    while (x >= width) { x -= width; y++; }
                    // The copy may end in the middle of another group.
                    if (groups != null && at < total && (x & mask) != 0)
                    {
                        var group = (int)groups[(y >> groupBits) * groupColumns + (x >> groupBits)] * 5;
                        greens = _codes[group];
                        reds = _codes[group + 1];
                        blues = _codes[group + 2];
                        alphas = _codes[group + 3];
                        distances = _codes[group + 4];
                    }
                    continue;
                }

                uint color;
                if (green < 256)
                {
                    var red = (uint)reds.Read(this);
                    var blue = (uint)blues.Read(this);
                    color = (uint)alphas.Read(this) << 24 | red << 16 | (uint)green << 8 | blue;
                }
                else
                {
                    if (cache == null) throw new InvalidOperationException("no cache");
                    color = cache[green - 280];
                }
                to[at++] = color;
                if (cache != null) cache[0x1e35a7bd * color >> 32 - cacheBits] = color;
                if (++x == width) { x = 0; y++; }
            }
        }

        private static uint Sum(uint a, uint b)
        {
            return (a & 0xff00ff00) + (b & 0xff00ff00) & 0xff00ff00 | (a & 0x00ff00ff) + (b & 0x00ff00ff) & 0x00ff00ff;
        }

        private static uint Mean(uint a, uint b) { return ((a ^ b) & 0xfefefefe) / 2 + (a & b); }

        private static int Part(uint color, int shift) { return (int)(color >> shift & 255); }

        private static uint Guess(int mode, uint left, uint top, uint corner, uint right)
        {
            switch (mode)
            {
                case 1: return left;
                case 2: return top;
                case 3: return right;
                case 4: return corner;
                case 5: return Mean(Mean(left, right), top);
                case 6: return Mean(left, corner);
                case 7: return Mean(left, top);
                case 8: return Mean(corner, top);
                case 9: return Mean(top, right);
                case 10: return Mean(Mean(left, corner), Mean(top, right));
                case 11:
                    int toLeft = 0, toTop = 0;
                    for (var shift = 0; shift < 32; shift += 8)
                    {
                        toLeft += Math.Abs(Part(top, shift) - Part(corner, shift));
                        toTop += Math.Abs(Part(left, shift) - Part(corner, shift));
                    }
                    return toLeft < toTop ? left : top;
                case 12:
                case 13:
                    uint result = 0;
                    var middle = Mean(left, top);
                    for (var shift = 0; shift < 32; shift += 8)
                    {
                        var value = mode == 12
                            ? Part(left, shift) + Part(top, shift) - Part(corner, shift)
                            : Part(middle, shift) + (Part(middle, shift) - Part(corner, shift)) / 2;
                        result |= (uint)(value < 0 ? 0 : value > 255 ? 255 : value) << shift;
                    }
                    return result;
                default: return 0xff000000;
            }
        }

        private void UndoGuess(Change change, int height)
        {
            var p = Pixels;
            int width = change.Width, across = Parts(width, change.Bits);
            p[0] = Sum(p[0], 0xff000000);
            for (var x = 1; x < width; x++) p[x] = Sum(p[x], p[x - 1]);
            for (var y = 1; y < height; y++)
            {
                var at = y * width;
                var modes = (y >> change.Bits) * across;
                p[at] = Sum(p[at], p[at - width]);
                for (var x = 1; x < width; x++)
                {
                    var i = at + x;
                    p[i] = Sum(p[i], Guess(Part(change.Data[modes + (x >> change.Bits)], 8) & 15,
                        p[i - 1], p[i - width], p[i - width - 1], p[i - width + 1]));
                }
            }
        }

        private void UndoColors(Change change, int height)
        {
            int width = change.Width, across = Parts(width, change.Bits);
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var how = change.Data[(y >> change.Bits) * across + (x >> change.Bits)];
                    var color = Pixels[y * width + x];
                    int green = (sbyte)(color >> 8), red = Part(color, 16), blue = Part(color, 0);
                    red += (sbyte)how * green >> 5;
                    blue += ((sbyte)(how >> 8) * green >> 5) + ((sbyte)(how >> 16) * (sbyte)red >> 5);
                    Pixels[y * width + x] = color & 0xff00ff00 | (uint)(red & 255) << 16 | (uint)(blue & 255);
                }
        }

        private void UndoGreen(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var green = Pixels[i] >> 8 & 255;
                Pixels[i] = Sum(Pixels[i], green << 16 | green);
            }
        }

        // Several palette numbers may share one pixel, so the picture widens: from the end to the start.
        private void UndoPalette(Change change, int height)
        {
            int width = change.Width, packed = Parts(width, change.Bits), size = 8 >> change.Bits, each = (1 << change.Bits) - 1;
            for (var y = height - 1; y >= 0; y--)
                for (var x = width - 1; x >= 0; x--)
                {
                    var number = Part(Pixels[y * packed + (x >> change.Bits)], 8) >> (x & each) * size & (1 << size) - 1;
                    Pixels[y * width + x] = change.Data[number];
                }
        }
    }
}
