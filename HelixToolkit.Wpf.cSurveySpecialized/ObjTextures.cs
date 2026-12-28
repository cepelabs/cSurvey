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

        public int CurrentLimit => currentLimit;

        // Frozen meshes and bitmaps can cross dispatchers. Recreate only the material
        // wrappers that must remain editable for texture upgrades and export.
        public Model3DGroup Attach(Model3DGroup frozen)
        {
            var images = new Dictionary<ImageBrush, Entry>();
            foreach (var entry in entries.Values)
            {
                foreach (var brush in entry.Brushes) images[brush] = entry;
                entry.Brushes.Clear();
            }
            var result = new Model3DGroup { Transform = frozen.Transform };
            foreach (GeometryModel3D part in frozen.Children)
            {
                var front = AttachMaterial(part.Material, images);
                result.Children.Add(new GeometryModel3D
                {
                    Geometry = part.Geometry, Transform = part.Transform, Material = front,
                    BackMaterial = part.BackMaterial == part.Material ? front : AttachMaterial(part.BackMaterial, images)
                });
            }
            return result;
        }

        private static Material AttachMaterial(Material source, Dictionary<ImageBrush, Entry> images)
        {
            if (source == null || images.Count == 0) return source;
            var group = source as MaterialGroup;
            if (group != null)
            {
                var copy = new MaterialGroup();
                foreach (var child in group.Children) copy.Children.Add(AttachMaterial(child, images));
                return copy;
            }
            var diffuse = source as DiffuseMaterial;
            var specular = source as SpecularMaterial;
            var emissive = source as EmissiveMaterial;
            var brush = (diffuse?.Brush ?? specular?.Brush ?? emissive?.Brush) as ImageBrush;
            Entry entry;
            if (brush == null || !images.TryGetValue(brush, out entry)) return source;
            var image = new ImageBrush(entry.Display)
            {
                Opacity = brush.Opacity, TileMode = brush.TileMode, Stretch = brush.Stretch,
                Transform = brush.Transform, RelativeTransform = brush.RelativeTransform,
                Viewport = brush.Viewport, ViewportUnits = brush.ViewportUnits,
                Viewbox = brush.Viewbox, ViewboxUnits = brush.ViewboxUnits,
                AlignmentX = brush.AlignmentX, AlignmentY = brush.AlignmentY
            };
            entry.Brushes.Add(image);
            if (diffuse != null) return new DiffuseMaterial(image) { Color = diffuse.Color, AmbientColor = diffuse.AmbientColor };
            if (specular != null) return new SpecularMaterial(image, specular.SpecularPower) { Color = specular.Color };
            return new EmissiveMaterial(image) { Color = emissive.Color };
        }

        // A superseded request returns null. Only the UI action may publish a complete batch.
        public Action PrepareLimit(int limit, System.Threading.CancellationToken token)
        {
            var decoded = new Dictionary<Entry, BitmapImage>();
            foreach (var entry in entries.Values)
            {
                if (token.IsCancellationRequested) return null;
                decoded.Add(entry, entry.Decode(limit));
            }
            if (token.IsCancellationRequested) return null;
            return () =>
            {
                if (token.IsCancellationRequested) return;
                long pixels = 0;
                foreach (var pair in decoded)
                {
                    pair.Key.Display = pair.Value;
                    pair.Key.Bind(pair.Value);
                    pixels += (long)pair.Value.PixelWidth * pair.Value.PixelHeight;
                }
                DisplayPixels = pixels;
                currentLimit = limit;
            };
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
