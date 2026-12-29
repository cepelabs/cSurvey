// --------------------------------------------------------------------------------------------------------------------
// <copyright file="TerrainVisual3D.cs" company="Helix 3D Toolkit">
//   http://helixtoolkit.codeplex.com, license: MIT
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace HelixToolkit.Wpf.cSurveySpecialized
{
    using System;
    using System.Windows;
    using System.Windows.Media;
    using System.Windows.Media.Media3D;

    /// <summary>
    /// A visual element that shows a terrain model.
    /// </summary>

    public class TerrainVisual3D : ModelVisual3D
    {
        /// <summary>
        /// The source property.
        /// </summary>
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            "Source", typeof(cITerrainElevation), typeof(TerrainVisual3D), new UIPropertyMetadata(null, SourceChanged));

                /// <summary>
        /// The visual child.
        /// </summary>
        private readonly ModelVisual3D visualChild;

        /// <summary>
        /// Initializes a new instance of the <see cref = "TerrainVisual3D" /> class.
        /// </summary>
        public TerrainVisual3D()
        {
            this.visualChild = new ModelVisual3D();
            this.Children.Add(this.visualChild);
        }

        /// <summary>
        /// Gets or sets the source terrain file.
        /// </summary>
        /// <value>The source.</value>
        public cITerrainElevation Source
        {
            get
            {
                return (cITerrainElevation)this.GetValue(SourceProperty);
            }

            set
            {
                this.SetValue(SourceProperty, value);
            }
        }

        /// <summary>
        /// The source changed.
        /// </summary>
        /// <param name="obj">
        /// The obj.
        /// </param>
        /// <param name="args">
        /// The args.
        /// </param>
        protected static void SourceChanged(DependencyObject obj, DependencyPropertyChangedEventArgs args)
        {
            ((TerrainVisual3D)obj).UpdateModel();
        }

        // A map-to-map edit leaves the grid and both sets of UVs unchanged.
        public bool ReplaceMap(System.Drawing.Bitmap image, double opacity)
        {
            if (image == null || !(oTerrainModel.Texture is MapTexture)) return false;
            var map = new MapTexture(image, opacity)
            {
                Left = oTerrainModel.Left, Right = oTerrainModel.Right,
                Top = oTerrainModel.Top, Bottom = oTerrainModel.Bottom
            };
            oTerrainModel.Texture = map;
            fullModel.Material = fullModel.BackMaterial = map.Material;
            if (preview != null) preview.Material = preview.BackMaterial = map.Material;
            return true;
        }

        public bool ChangeOpacity(double opacity)
        {
            // Share the bitmap and both meshes. Only replace the frozen material.
            var source = fullModel.Material as DiffuseMaterial;
            var group = fullModel.Material as MaterialGroup;
            if (group != null)
                foreach (var child in group.Children)
                    if (child is DiffuseMaterial) { source = (DiffuseMaterial)child; break; }
            if (source == null || source.Brush == null) return false;
            var image = source.Brush as ImageBrush;
            Brush brush = image == null ? source.Brush.CloneCurrentValue() : new ImageBrush(image.ImageSource)
            {
                Stretch = image.Stretch, TileMode = image.TileMode, Transform = image.Transform,
                RelativeTransform = image.RelativeTransform, Viewbox = image.Viewbox, Viewport = image.Viewport,
                ViewboxUnits = image.ViewboxUnits, ViewportUnits = image.ViewportUnits,
                AlignmentX = image.AlignmentX, AlignmentY = image.AlignmentY
            };
            brush.Opacity = opacity;
            Material replacement = new DiffuseMaterial(brush) { Color = source.Color, AmbientColor = source.AmbientColor };
            if (group != null)
            {
                var copy = new MaterialGroup();
                foreach (var child in group.Children) copy.Children.Add(child == source ? replacement : child);
                replacement = copy;
            }
            if (replacement.CanFreeze) replacement.Freeze();
            oTerrainModel.Texture.Material = replacement;
            fullModel.Material = fullModel.BackMaterial = replacement;
            if (preview != null) preview.Material = preview.BackMaterial = replacement;
            return true;
        }

        public void UpdateTexture()
        {
            GeometryModel3D oModel = fullModel;

            TerrainTexture oTexture;
            if (this.Source.Image == null)
            {
                SlopeTexture oSlopeTexture = new SlopeTexture(10);
                oSlopeTexture.Brush = new SolidColorBrush(Colors.Gray);
                oSlopeTexture.Brush.Opacity = this.Source.Opacity;
                oSlopeTexture.Brush.Freeze();
                oTexture = oSlopeTexture;
            }
            else
            {
                MapTexture oMapTexture = new MapTexture(this.Source.Image, this.Source.Opacity) { Left = oTerrainModel.Left, Right = oTerrainModel.Right, Top = oTerrainModel.Top, Bottom = oTerrainModel.Bottom };
                oTexture = oMapTexture;
            }
            oModel.Material = oTexture.Material;
            oModel.BackMaterial = oTexture.Material;
            if (preview != null && visualChild.Content == preview) SetPreview(true);
        }

        TerrainModel oTerrainModel;
        private GeometryModel3D fullModel;
        private GeometryModel3D preview;

        // Sample the existing grid, including its boundary and exact texture coordinates.
        private static GeometryModel3D BuildPreview(GeometryModel3D model, int columns)
        {
            var mesh = model.Geometry as MeshGeometry3D;
            if (mesh == null || mesh.Positions.Count < 120000 || columns < 2 ||
                mesh.Positions.Count % columns != 0) return null;
            int rows = mesh.Positions.Count / columns;
            if (rows < 2) return null;
            var points = new System.Collections.Generic.List<Point3D>();
            var uv = new PointCollection();
            bool mapped = mesh.TextureCoordinates.Count == mesh.Positions.Count;
            int width = Math.Min(160, columns);
            int height = Math.Min(160, rows);
            for (int y = 0; y < height; y++)
            {
                int offset = (int)((long)y * (rows - 1) / (height - 1)) * columns;
                for (int x = 0; x < width; x++)
                {
                    int i = offset + (int)((long)x * (columns - 1) / (width - 1));
                    points.Add(mesh.Positions[i]);
                    if (mapped) uv.Add(mesh.TextureCoordinates[i]);
                }
            }
            var builder = new MeshBuilder(false, false);
            builder.AddRectangularMesh(points, width);
            var reduced = builder.ToMesh();
            if (mapped) reduced.TextureCoordinates = uv;
            reduced.Freeze();
            return new GeometryModel3D { Geometry = reduced };
        }

        public bool SetPreview(bool navigating)
        {
            if (preview == null) return false;
            if (navigating)
            {
                preview.Material = fullModel.Material;
                preview.BackMaterial = fullModel.BackMaterial;
            }
            visualChild.Content = navigating ? preview : fullModel;
            return navigating;
        }

        /// <summary>
        /// Updates the model.
        /// </summary>
        private void UpdateModel()
        {
            //var r = new TerrainModel();
            oTerrainModel = new TerrainModel();
            oTerrainModel.Load(this.Source);

            //r.Texture = new SlopeDirectionTexture(0);
            //r.Texture = new SlopeTexture(8);
            if (this.Source.Image == null)
            {
                SlopeTexture oTexture = new SlopeTexture(10);
                oTexture.Brush = new SolidColorBrush(Colors.Gray);
                oTexture.Brush.Opacity = this.Source.Opacity;
                oTexture.Brush.Freeze();
                oTerrainModel.Texture = oTexture;
            }
            else
            {
                oTerrainModel.Texture = new MapTexture(this.Source.Image, this.Source.Opacity) { Left = oTerrainModel.Left, Right = oTerrainModel.Right, Top = oTerrainModel.Top, Bottom = oTerrainModel.Bottom };
            }
            fullModel = oTerrainModel.CreateModel(this.Source.Lod);
            preview = BuildPreview(fullModel, oTerrainModel.Width / this.Source.Lod);
            this.visualChild.Content = fullModel;
        }

    }
}