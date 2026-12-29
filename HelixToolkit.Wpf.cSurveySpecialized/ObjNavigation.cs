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

        private readonly Rect3D bounds;
        private List<Task<MeshGeometry3D>> distantJobs;
        private Model3DGroup distant;
        private List<Task<MeshGeometry3D>> minimalJobs;
        private Model3DGroup minimal;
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
            bounds = visual.Transform.TransformBounds(full.Bounds);
            foreach (GeometryModel3D part in full.Children)
            {
                var mesh = part.Geometry as MeshGeometry3D;
                jobs.Add(mesh != null && mesh.IsFrozen && mesh.TriangleIndices.Count >= 90000
                    ? Cache.GetValue(mesh, Queue) : null);
            }
        }

        // Conservative bounds: do not cull intersecting blocks or non-standard cameras.
        public double ScreenPixels(ProjectionCamera camera, double width, double height)
        {
            if (camera == null || width <= 0 || height <= 0 || bounds.IsEmpty ||
                !camera.Transform.Value.IsIdentity) return double.PositiveInfinity;
            var center = bounds.Location + new Vector3D(bounds.SizeX, bounds.SizeY, bounds.SizeZ) * 0.5;
            double radius = (center - bounds.Location).Length;
            var forward = camera.LookDirection;
            var right = Vector3D.CrossProduct(forward, camera.UpDirection);
            if (right.LengthSquared == 0) return double.PositiveInfinity;
            forward.Normalize();
            right.Normalize();
            var up = Vector3D.CrossProduct(right, forward);
            var delta = center - camera.Position;
            double depth = Vector3D.DotProduct(delta, forward);
            double x = Math.Abs(Vector3D.DotProduct(delta, right));
            double y = Math.Abs(Vector3D.DotProduct(delta, up));
            var ortho = camera as OrthographicCamera;
            if (ortho != null && ortho.Width > 0)
            {
                if (x > ortho.Width / 2 + radius || y > ortho.Width * height / width / 2 + radius) return 0;
                return Math.Max(1, width * 2 * radius / ortho.Width);
            }
            var perspective = camera as PerspectiveCamera;
            if (perspective == null) return double.PositiveInfinity;
            if (depth + radius < 0) return 0;
            if (depth <= radius) return double.PositiveInfinity;
            double tx = Math.Tan(perspective.FieldOfView * Math.PI / 360);
            double ty = tx * height / width;
            if (x > tx * depth + radius * Math.Sqrt(1 + tx * tx) ||
                y > ty * depth + radius * Math.Sqrt(1 + ty * ty)) return 0;
            return Math.Max(1, width * radius / (tx * (depth - radius)));
        }

        public bool IsCulled => visual.Content == null;

        public bool UsingMinimal => minimal != null && visual.Content == minimal;
        public bool UsingCoarse => UsingMinimal || (distant != null && visual.Content == distant);

        public bool Navigate(double pixels, bool untextured, bool coarse = false, bool useMinimal = false)
        {
            var previous = visual.Content;
            if (pixels == 0)
            {
                visual.Content = null;
                return previous != null;
            }
            if ((useMinimal || coarse || pixels < 220) && untextured && finished)
            {
                if (distantJobs == null)
                {
                    distantJobs = new List<Task<MeshGeometry3D>>();
                    for (int i = 0; i < jobs.Count; i++)
                    {
                        var mesh = jobs[i]?.Result ?? ((GeometryModel3D)full.Children[i]).Geometry as MeshGeometry3D;
                        distantJobs.Add(mesh != null && mesh.IsFrozen && mesh.TriangleIndices.Count >= 18000
                            ? Queue(mesh, true) : null);
                    }
                }
                if (distant == null && !distantJobs.Exists(job => job != null && !job.IsCompleted))
                    distant = BuildPreview(true, distantJobs);
                if (distant != null)
                {
                    if (useMinimal && minimalJobs == null)
                    {
                        minimalJobs = new List<Task<MeshGeometry3D>>();
                        foreach (GeometryModel3D part in distant.Children)
                        {
                            var mesh = part.Geometry as MeshGeometry3D;
                            minimalJobs.Add(mesh != null && mesh.IsFrozen && mesh.TriangleIndices.Count >= 3000
                                ? Queue(mesh, true, true) : null);
                        }
                    }
                    if (useMinimal && minimal == null && !minimalJobs.Exists(job => job != null && !job.IsCompleted))
                        minimal = BuildPreview(true, minimalJobs, distant);
                    visual.Content = useMinimal && minimal != null ? minimal : distant;
                    return previous != visual.Content;
                }
            }
            if (!SetPreview(true, untextured)) visual.Content = full;
            return previous != visual.Content;
        }

        private static Task<MeshGeometry3D> Queue(MeshGeometry3D mesh) => Queue(mesh, false);

        private static Task<MeshGeometry3D> Queue(MeshGeometry3D mesh, bool distant, bool minimal = false)
        {
            // A backlog of unloaded surveys must not keep their meshes alive.
            var weak = new WeakReference<MeshGeometry3D>(mesh);
            return Task.Factory.StartNew(() =>
            {
                MeshGeometry3D source;
                if (!weak.TryGetTarget(out source)) return null;
                try
                {
                    if (minimal) return Simplify(source, 18, true);
                    if (distant) return Simplify(source, 48, true) ?? Simplify(source, 24, true);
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
                if (visual.Content != full) visual.Content = full;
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

        private Model3DGroup BuildPreview(bool untextured, List<Task<MeshGeometry3D>> coarse = null, Model3DGroup fallback = null)
        {
            var model = new Model3DGroup { Transform = full.Transform };
            for (int i = 0; i < jobs.Count; i++)
            {
                var part = (GeometryModel3D)(fallback ?? full).Children[i];
                var mesh = coarse?[i]?.Result ?? (fallback == null && finished ? jobs[i]?.Result : null);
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
        private static MeshGeometry3D Simplify(MeshGeometry3D mesh, int resolution, bool omitTexture = false)
        {
            var points = mesh.Positions;
            var indices = mesh.TriangleIndices;
            var uv = mesh.TextureCoordinates;
            var normals = mesh.Normals;
            var bounds = mesh.Bounds;
            double extent = Math.Max(bounds.SizeX, Math.Max(bounds.SizeY, bounds.SizeZ));
            if (!(extent > 0) || indices.Count % 3 != 0 || points.Count > 12000000) return null;
            bool textured = !omitTexture && uv.Count == points.Count;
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
