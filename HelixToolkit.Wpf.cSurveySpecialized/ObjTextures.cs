using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace HelixToolkit.Wpf.cSurveySpecialized
{
    // One entry per encoded image, even when multiple OBJ materials share it.
    public sealed class ObjTextures
    {
        private sealed class Entry
        {
            public byte[] Bytes;
            public int Width, Height;
            public readonly List<ImageBrush> Brushes = new List<ImageBrush>();
            public BitmapImage Display;

            public BitmapImage Decode(int limit)
            {
                using (var stream = new MemoryStream(Bytes, false))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    if (limit > 0 && Math.Max(Width, Height) > limit)
                    {
                        if (Width >= Height) image.DecodePixelWidth = limit;
                        else image.DecodePixelHeight = limit;
                    }
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }

            public void Bind(BitmapImage source)
            {
                foreach (var brush in Brushes) brush.ImageSource = source;
            }
        }

        private readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private int currentLimit = -1;
        public long DisplayPixels { get; private set; }

        public ObjTextures(Model3DGroup model, Func<string, byte[]> source, int limit)
        {
            var seen = new HashSet<Material>();
            foreach (GeometryModel3D part in model.Children)
            {
                Visit(part.Material, source, seen);
                Visit(part.BackMaterial, source, seen);
            }
            SetLimit(limit);
        }

        private void Visit(Material material, Func<string, byte[]> source, HashSet<Material> seen)
        {
            if (material == null || !seen.Add(material)) return;
            var group = material as MaterialGroup;
            if (group != null)
            {
                foreach (var child in group.Children) Visit(child, source, seen);
                return;
            }
            var brush = ((material as DiffuseMaterial)?.Brush ??
                         (material as SpecularMaterial)?.Brush ??
                         (material as EmissiveMaterial)?.Brush) as ImageBrush;
            var uri = (brush?.ImageSource as BitmapImage)?.UriSource;
            if (uri == null) return;
            var path = uri.IsAbsoluteUri && uri.IsFile ? uri.LocalPath : uri.ToString();
            Entry entry;
            if (!entries.TryGetValue(path, out entry))
            {
                var bytes = source(Path.GetFileName(path)) ?? File.ReadAllBytes(path);
                using (var stream = new MemoryStream(bytes, false))
                {
                    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    entry = new Entry { Bytes = bytes, Width = frame.PixelWidth, Height = frame.PixelHeight };
                }
                entries.Add(path, entry);
            }
            entry.Brushes.Add(brush);
        }

        public void SetLimit(int limit)
        {
            if (currentLimit == limit) return;
            currentLimit = -1;
            long pixels = 0;
            foreach (var entry in entries.Values)
            {
                entry.Display = entry.Decode(limit);
                entry.Bind(entry.Display);
                pixels += (long)entry.Display.PixelWidth * entry.Display.PixelHeight;
            }
            DisplayPixels = pixels;
            currentLimit = limit;
        }

        // Export temporarily binds original resolution. The caller restores even on error.
        public void ExportResolution(bool exporting)
        {
            foreach (var entry in entries.Values)
            {
                if (entry.Display.PixelWidth == entry.Width && entry.Display.PixelHeight == entry.Height) continue;
                entry.Bind(exporting ? entry.Decode(0) : entry.Display);
            }
        }
    }
}
