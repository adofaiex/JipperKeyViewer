using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Util
{
    internal static class KvGif
    {
        // Check the logical canvas and individual image blocks before the native decoder allocates.
        private static int Inspect(Stream stream, out int width, out int height)
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, true);
            string signature = new string(reader.ReadChars(6));
            if (signature != "GIF87a" && signature != "GIF89a") throw new InvalidDataException("Invalid GIF header");
            width = reader.ReadUInt16();
            height = reader.ReadUInt16();
            if (width == 0 || height == 0 || width > 2048 || height > 2048)
                throw new InvalidDataException("GIF dimensions must be 1–2048 px");
            int flags = reader.ReadByte();
            stream.Position += 2;
            if ((flags & 128) != 0) stream.Position += 6 << (flags & 7);
            int count = 0;
            while (true)
            {
                int block = reader.ReadByte();
                if (block == 0x3b) break;
                if (block == 0x2c)
                {
                    int x = reader.ReadUInt16(), y = reader.ReadUInt16();
                    int w = reader.ReadUInt16(), h = reader.ReadUInt16();
                    if (w == 0 || h == 0 || x + w > width || y + h > height || ++count > 256)
                        throw new InvalidDataException("Invalid GIF frame or more than 256 frames");
                    flags = reader.ReadByte();
                    if ((flags & 128) != 0) stream.Position += 6 << (flags & 7);
                    stream.Position++; // LZW minimum code size
                }
                else if (block == 0x21) stream.Position++;
                else throw new InvalidDataException("Unknown GIF block");
                int size;
                while ((size = reader.ReadByte()) != 0) stream.Position += size;
            }
            if (count == 0) throw new InvalidDataException("Empty GIF");
            stream.Position = 0;
            return count;
        }

        internal static KvImageClip Decode(Stream stream, long available)
        {
            int count = Inspect(stream, out int width, out int height);
            var ends = new int[count];
            var clip = new KvImageClip(ends, width, height, available);
            using var gif = System.Drawing.Image.FromStream(stream);
            if (gif.Width != width || gif.Height != height || gif.GetFrameCount(FrameDimension.Time) != count)
                throw new InvalidDataException("Unexpected GIF frame layout");
            byte[] delays = Array.IndexOf(gif.PropertyIdList, 0x5100) < 0 ? null : gif.GetPropertyItem(0x5100).Value;
            var pixels = new byte[width * height * 4];
            try
            {
                for (int i = 0; i < count; i++)
                {
                    int delay = delays != null && delays.Length >= (i + 1) * 4 ? BitConverter.ToUInt16(delays, i * 4) : 0;
                    ends[i] = (i == 0 ? 0 : ends[i - 1]) + (delay == 0 ? 100 : delay * 10);
                    gif.SelectActiveFrame(FrameDimension.Time, i);
                    using var bitmap = new Bitmap(gif);
                    var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        for (int y = 0; y < height; y++)
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, (height - 1 - y) * width * 4, width * 4);
                    }
                    finally { bitmap.UnlockBits(data); }
                    var texture = new Texture2D(width, height, TextureFormat.BGRA32, false);
                    clip.Frames[i] = texture;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.LoadRawTextureData(pixels);
                    texture.Apply(false, true);
                }
                return clip;
            }
            catch
            {
                clip.Release();
                throw;
            }
        }
    }
}
