using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Media.Media3D;

namespace HelixToolkit.Wpf.cSurveySpecialized
{
    // Only frozen meshes cross threads. Materials and scene nodes stay on the UI thread.
    public sealed class ObjNavigation
    {
        private static readonly ConditionalWeakTable<MeshGeometry3D, Task<MeshGeometry3D>> Cache =
            new ConditionalWeakTable<MeshGeometry3D, Task<MeshGeometry3D>>();
        private static readonly TaskScheduler Worker =
            new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, 1).ExclusiveScheduler;

        private readonly ModelVisual3D visual;
        private readonly Model3DGroup full;
        private readonly List<Task<MeshGeometry3D>> jobs = new List<Task<MeshGeometry3D>>();
        private Model3DGroup reduced;
        private bool finished;
        private Model3DGroup plain;
        private readonly Material navigationMaterial = new DiffuseMaterial(System.Windows.Media.Brushes.SlateGray);

        public ObjNavigation(ModelVisual3D visual)
        {
            this.visual = visual;
            full = (Model3DGroup)visual.Content;
            foreach (GeometryModel3D part in full.Children)
            {
                var mesh = part.Geometry as MeshGeometry3D;
                jobs.Add(mesh != null && mesh.IsFrozen && mesh.TriangleIndices.Count >= 90000
                    ? Cache.GetValue(mesh, Queue) : null);
            }
        }

        private static Task<MeshGeometry3D> Queue(MeshGeometry3D mesh)
        {
            // A backlog of unloaded surveys must not keep their meshes alive.
            var weak = new WeakReference<MeshGeometry3D>(mesh);
            return Task.Factory.StartNew(() =>
            {
                MeshGeometry3D source;
                if (!weak.TryGetTarget(out source)) return null;
                try
                {
                    var model = Simplify(source, 192);
                    // Large, folded scans can exceed the cell or triangle budget.
                    if (model == null && source.TriangleIndices.Count > 900000)
                        model = Simplify(source, 80);
                    return model;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.TraceWarning("OBJ LOD: {0}", ex);
                    return null;
                }
            }, System.Threading.CancellationToken.None, TaskCreationOptions.None, Worker);
        }

        public bool Preparing => !finished && jobs.Exists(job => job != null && !job.IsCompleted);

        public bool SetPreview(bool enabled, bool untextured = true)
        {
            if (!enabled)
            {
                if (visual.Content == reduced || visual.Content == plain) visual.Content = full;
                return false;
            }
            if (!finished && !Preparing)
            {
                finished = true;
                plain = null; // Rebuild if the first drag preceded mesh simplification.
                if (jobs.Exists(job => job != null && job.Result != null))
                    reduced = BuildPreview(false);
            }
            if (untextured && plain == null) plain = BuildPreview(true);
            var target = untextured ? plain : reduced;
            if (target == null) return false;
            visual.Content = target;
            return true;
        }

        private Model3DGroup BuildPreview(bool untextured)
        {
            var model = new Model3DGroup { Transform = full.Transform };
            for (int i = 0; i < jobs.Count; i++)
            {
                var part = (GeometryModel3D)full.Children[i];
                var mesh = finished ? jobs[i]?.Result : null;
                model.Children.Add(new GeometryModel3D
                {
                    Geometry = mesh ?? part.Geometry, Transform = part.Transform,
                    Material = untextured && part.Material != null ? navigationMaterial : part.Material,
                    BackMaterial = untextured && part.BackMaterial != null ? navigationMaterial : part.BackMaterial
                });
            }
            return model;
        }

        // Cluster nearby vertices within one material. Separate distant UV islands
        // and keep the original position, UV and normal of each representative.
        private static MeshGeometry3D Simplify(MeshGeometry3D mesh, int resolution)
        {
            var points = mesh.Positions;
            var indices = mesh.TriangleIndices;
            var uv = mesh.TextureCoordinates;
            var normals = mesh.Normals;
            var bounds = mesh.Bounds;
            double extent = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ));
            if (!(extent > 0) || indices.Count % 3 != 0 || points.Count > 12000000) return null;
            bool textured = uv.Count == points.Count;
            bool smooth = normals.Count == points.Count;
            double scale = Math.Min(resolution, Math.Sqrt(indices.Count / 36.0)) / extent;
            var cells = new Dictionary<long, int>();
            var remap = new int[points.Count];
            var result = new MeshGeometry3D();
            // The default empty collections of a new WPF mesh can be frozen.
            var positions = new Point3DCollection();
            var tex = new System.Windows.Media.PointCollection();
            var vectors = new Vector3DCollection();
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                long key = ((long)((p.X - bounds.X) * scale) << 16)
                         | ((long)((p.Y - bounds.Y) * scale) << 8)
                         | (long)((p.Z - bounds.Z) * scale);
                if (textured)
                {
                    var t = uv[i];
                    if (Math.Abs(t.X) > 16000 || Math.Abs(t.Y) > 16000) return null;
                    key = (key << 40) | (((long)Math.Floor(t.X * 32) & 1048575) << 20)
                                      | ((long)Math.Floor(t.Y * 32) & 1048575);
                }
                int mapped;
                if (!cells.TryGetValue(key, out mapped))
                {
                    if (cells.Count >= 160000) return null;
                    mapped = positions.Count;
                    cells.Add(key, mapped);
                    positions.Add(p);
                    if (textured) tex.Add(uv[i]);
                    if (smooth) vectors.Add(normals[i]);
                }
                remap[i] = mapped;
            }
            var triangles = new System.Windows.Media.Int32Collection();
            int limit = Math.Min(900000, indices.Count / 2);
            for (int i = 0; i < indices.Count; i += 3)
            {
                int a = remap[indices[i]], b = remap[indices[i + 1]], c = remap[indices[i + 2]];
                if (a == b || b == c || a == c) continue;
                if (triangles.Count >= limit) return null;
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }
            if (triangles.Count < 3) return null;
            result.Positions = positions;
            result.TriangleIndices = triangles;
            if (textured) result.TextureCoordinates = tex;
            if (smooth) result.Normals = vectors;
            result.Freeze();
            return result;
        }
    }
}
