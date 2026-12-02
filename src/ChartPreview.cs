using System;
using System.Collections.Generic;

namespace VoyageRecorder
{
    /// <summary>
    /// Renders a dark-navy nautical chart preview (RGBA32 bytes, bottom-to-top rows for Unity <c>Texture2D</c>)
    /// styled after Chartroom Voyages: smooth Gaussian heatmap glow (blue -> violet -> amber -> red), crisp islands,
    /// ordered route legs, and start/checkpoint/finish markers. Pure C# so it is offline-testable.
    /// </summary>
    internal static class ChartPreview
    {
        private const double MinCourseSpanDeg = 0.45;
        private const double MinWorldSpanDeg = 2.4;

        internal sealed class WorldIsland
        {
            public int IslandNumber;
            public double Lat;
            public double Lon;
            public double ReachDeg;
            public bool Secret;
        }

        private static readonly Dictionary<int, List<VanillaIslandShapes.Shape>> ShapesByIslandNumber = BuildShapeIndex();

        private static Dictionary<int, List<VanillaIslandShapes.Shape>> BuildShapeIndex()
        {
            var map = new Dictionary<int, List<VanillaIslandShapes.Shape>>();
            foreach (var shape in VanillaIslandShapes.All)
            {
                int bestNum = -1;
                double bestDist = 0.01;
                foreach (var isl in ChartroomCatalog.VanillaIslands)
                {
                    if (!isl.Number.HasValue) continue;
                    double d = Math.Abs(isl.Lat - shape.Lat) + Math.Abs(isl.Lon - shape.Lon);
                    if (d < bestDist) { bestDist = d; bestNum = isl.Number.Value; }
                }
                // Fire Fish Lagoon root shapes share the lagoon center (28.1501, 3.0152); attach them to Fire Fish Town (26).
                if (bestNum < 0 && Math.Abs(shape.Lat - 28.1501) + Math.Abs(shape.Lon - 3.0152) < 0.01)
                    bestNum = 26;
                if (bestNum < 0) continue;
                if (!map.TryGetValue(bestNum, out var list)) map[bestNum] = list = new List<VanillaIslandShapes.Shape>();
                list.Add(shape);
            }
            return map;
        }

        public static byte[] RenderCourse(
            ChartroomCatalog.CourseBoard board,
            int width,
            int height,
            double? playerLat = null,
            double? playerLon = null,
            bool showSpoilers = false,
            IList<WorldIsland> worldIslands = null)
        {
            var pixels = new byte[width * height * 4];
            FillSeaGradient(pixels, width, height);
            DrawBorder(pixels, width, height, 2, 46, 74, 88, 255);
            if (board == null) return pixels;

            var allRoutePoints = CollectRoutePlaces(board);
            var routePoints = showSpoilers ? allRoutePoints : allRoutePoints.FindAll(p => !p.Secret);
            if (routePoints.Count == 0) routePoints = allRoutePoints;
            if (routePoints.Count == 0) return pixels;

            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;
            foreach (var p in routePoints)
            {
                double pad = Math.Max(p.ReachDeg, 0.06);
                if (p.Lat - pad < minLat) minLat = p.Lat - pad;
                if (p.Lat + pad > maxLat) maxLat = p.Lat + pad;
                if (p.Lon - pad < minLon) minLon = p.Lon - pad;
                if (p.Lon + pad > maxLon) maxLon = p.Lon + pad;
            }

            ChartroomCatalog.HeatmapLevel heatmap = ChooseHeatmapLevel(board.HeatmapLevels, maxLat - minLat, maxLon - minLon);
            var activeCells = ActiveCells(heatmap, showSpoilers);
            if (heatmap != null)
            {
                foreach (var cell in activeCells)
                {
                    double cLat = (cell.LatIndex + 0.5) * heatmap.CellDegrees;
                    double cLon = (cell.LonIndex + 0.5) * heatmap.CellDegrees;
                    if (cLat < minLat) minLat = cLat;
                    if (cLat > maxLat) maxLat = cLat;
                    if (cLon < minLon) minLon = cLon;
                    if (cLon > maxLon) maxLon = cLon;
                }
            }

            FitBounds(ref minLat, ref maxLat, ref minLon, ref maxLon, MinCourseSpanDeg, 0.18, width / (double)height);
            int padPx = 10, innerW = width - padPx * 2, innerH = height - padPx * 2;
            double lonSpan = maxLon - minLon, latSpan = maxLat - minLat;

            int ToX(double lon) => padPx + (int)Math.Round((lon - minLon) / lonSpan * innerW);
            int ToY(double lat) => padPx + (int)Math.Round((lat - minLat) / latSpan * innerH);

            DrawGrid(pixels, width, height, padPx, minLat, maxLat, minLon, maxLon, ToX, ToY);
            DrawBaseIslands(pixels, width, height, board.World, minLat, maxLat, minLon, maxLon, latSpan, innerH, ToX, ToY, showSpoilers, worldIslands);

            if (heatmap != null && activeCells.Count > 0)
                DrawSmoothHeatmap(pixels, width, height, padPx, heatmap.CellDegrees, activeCells, minLat, minLon, latSpan, lonSpan, innerW, innerH);

            if (board.Ordered && routePoints.Count >= 2)
            {
                for (int i = 0; i < routePoints.Count - 1; i++)
                {
                    var a = routePoints[i];
                    var b = routePoints[i + 1];
                    DrawThickLine(pixels, width, height, ToX(a.Lon), ToY(a.Lat), ToX(b.Lon), ToY(b.Lat), 2, 168, 212, 236, 210);
                }
            }

            foreach (var cp in board.Checkpoints)
            {
                if (!showSpoilers && cp.Secret) continue;
                int cx = ToX(cp.Lon), cy = ToY(cp.Lat);
                int reachPx = Math.Max(6, Math.Min(24, (int)Math.Round(cp.ReachDeg / latSpan * innerH)));
                DrawCircle(pixels, width, height, cx, cy, reachPx, 130, 186, 214, 150);
                FillCircle(pixels, width, height, cx, cy, 4, 242, 198, 78, 255);
                DrawCircle(pixels, width, height, cx, cy, 4, 20, 28, 34, 255);
            }

            if (board.Start != null && (showSpoilers || !board.Start.Secret))
            {
                int sx = ToX(board.Start.Lon), sy = ToY(board.Start.Lat);
                FillCircle(pixels, width, height, sx, sy, 6, 76, 204, 108, 255);
                DrawCircle(pixels, width, height, sx, sy, 6, 14, 34, 22, 255);
            }

            if (board.Finish != null && (showSpoilers || !board.Finish.Secret))
            {
                int fx = ToX(board.Finish.Lon), fy = ToY(board.Finish.Lat);
                FillCircle(pixels, width, height, fx, fy, 6, 230, 74, 62, 255);
                DrawCircle(pixels, width, height, fx, fy, 6, 44, 14, 12, 255);
            }

            if (playerLat.HasValue && playerLon.HasValue)
            {
                int px = ToX(playerLon.Value), py = ToY(playerLat.Value);
                if (px >= padPx && px <= width - padPx && py >= padPx && py <= height - padPx)
                {
                    FillCircle(pixels, width, height, px, py, 4, 255, 255, 255, 255);
                    DrawCircle(pixels, width, height, px, py, 5, 16, 24, 30, 255);
                }
            }

            return pixels;
        }

        public static byte[] RenderTrackSelection(
            VoyageExport.ParsedLog log,
            int fromIndex,
            int toIndex,
            int width,
            int height,
            bool showSpoilers = false,
            IList<WorldIsland> worldIslands = null)
        {
            var pixels = new byte[width * height * 4];
            FillSeaGradient(pixels, width, height);
            DrawBorder(pixels, width, height, 2, 46, 74, 88, 255);
            if (log == null || log.Points.Count < 2) return pixels;

            int from = Math.Max(0, Math.Min(log.Points.Count - 1, fromIndex));
            int to = Math.Max(from, Math.Min(log.Points.Count - 1, toIndex));

            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;
            foreach (var p in log.Points)
            {
                if (p.Lat < minLat) minLat = p.Lat;
                if (p.Lat > maxLat) maxLat = p.Lat;
                if (p.Lon < minLon) minLon = p.Lon;
                if (p.Lon > maxLon) maxLon = p.Lon;
            }

            FitBounds(ref minLat, ref maxLat, ref minLon, ref maxLon, 0.08, 0.22, width / (double)height);
            int padPx = 10, innerW = width - padPx * 2, innerH = height - padPx * 2;
            double lonSpan = maxLon - minLon, latSpan = maxLat - minLat;
            int ToX(double lon) => padPx + (int)Math.Round((lon - minLon) / lonSpan * innerW);
            int ToY(double lat) => padPx + (int)Math.Round((lat - minLat) / latSpan * innerH);

            DrawGrid(pixels, width, height, padPx, minLat, maxLat, minLon, maxLon, ToX, ToY);

            string worldKey = VoyageExport.WorldKey(log.World);
            DrawBaseIslands(pixels, width, height, worldKey, minLat, maxLat, minLon, maxLon, latSpan, innerH, ToX, ToY, showSpoilers, worldIslands);

            // Full track in muted slate-blue so the selected stretch stands out clearly.
            for (int i = 1; i < log.Points.Count; i++)
            {
                var a = log.Points[i - 1];
                var b = log.Points[i];
                if (Math.Abs(b.Lat - a.Lat) > 5.0 || Math.Abs(b.Lon - a.Lon) > 5.0) continue;
                DrawThickLine(pixels, width, height, ToX(a.Lon), ToY(a.Lat), ToX(b.Lon), ToY(b.Lat), 1, 104, 150, 174, b.NewSession ? (byte)85 : (byte)150);
            }

            // Selected stretch in bright amber-gold, with subtle markers on intermediate points.
            for (int i = from + 1; i <= to; i++)
            {
                var a = log.Points[i - 1];
                var b = log.Points[i];
                if (Math.Abs(b.Lat - a.Lat) > 5.0 || Math.Abs(b.Lon - a.Lon) > 5.0) continue;
                if (b.NewSession)
                    DrawThickLine(pixels, width, height, ToX(a.Lon), ToY(a.Lat), ToX(b.Lon), ToY(b.Lat), 1, 168, 212, 236, 175);
                else
                    DrawThickLine(pixels, width, height, ToX(a.Lon), ToY(a.Lat), ToX(b.Lon), ToY(b.Lat), 2, 246, 198, 84, 255);
            }
            for (int i = from + 1; i < to; i++)
            {
                var pt = log.Points[i];
                if (pt.Event == "mark" || to - from <= 20)
                    FillCircle(pixels, width, height, ToX(pt.Lon), ToY(pt.Lat), 2, 246, 198, 84, 240);
            }

            var startPt = log.Points[from];
            FillCircle(pixels, width, height, ToX(startPt.Lon), ToY(startPt.Lat), 6, 76, 204, 108, 255);
            DrawCircle(pixels, width, height, ToX(startPt.Lon), ToY(startPt.Lat), 6, 14, 34, 22, 255);

            var endPt = log.Points[to];
            FillCircle(pixels, width, height, ToX(endPt.Lon), ToY(endPt.Lat), 6, 230, 74, 62, 255);
            DrawCircle(pixels, width, height, ToX(endPt.Lon), ToY(endPt.Lat), 6, 44, 14, 12, 255);

            return pixels;
        }

        public static byte[] RenderDraftCourse(
            IList<VoyageExport.CourseStopInput> stops,
            string worldKey,
            bool ordered,
            double? playerLat,
            double? playerLon,
            int width,
            int height,
            bool showSpoilers = false,
            IList<WorldIsland> worldIslands = null)
        {
            var pixels = new byte[width * height * 4];
            FillSeaGradient(pixels, width, height);
            DrawBorder(pixels, width, height, 2, 46, 74, 88, 255);

            bool isVanilla = string.Equals(worldKey, "vanilla", StringComparison.OrdinalIgnoreCase);
            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;

            if (stops != null && stops.Count > 0)
            {
                foreach (var s in stops)
                {
                    if (s.Lat < minLat) minLat = s.Lat;
                    if (s.Lat > maxLat) maxLat = s.Lat;
                    if (s.Lon < minLon) minLon = s.Lon;
                    if (s.Lon > maxLon) maxLon = s.Lon;
                }
            }
            else if (worldIslands != null && worldIslands.Count > 0)
            {
                foreach (var isl in worldIslands)
                {
                    if (!showSpoilers && isl.Secret) continue;
                    if (isl.Lat < minLat) minLat = isl.Lat;
                    if (isl.Lat > maxLat) maxLat = isl.Lat;
                    if (isl.Lon < minLon) minLon = isl.Lon;
                    if (isl.Lon > maxLon) maxLon = isl.Lon;
                }
            }
            else if (isVanilla)
            {
                foreach (var isl in ChartroomCatalog.VanillaIslands)
                {
                    if (!showSpoilers && isl.Secret) continue;
                    if (isl.Lat < minLat) minLat = isl.Lat;
                    if (isl.Lat > maxLat) maxLat = isl.Lat;
                    if (isl.Lon < minLon) minLon = isl.Lon;
                    if (isl.Lon > maxLon) maxLon = isl.Lon;
                }
            }
            else if (playerLat.HasValue && playerLon.HasValue)
            {
                minLat = playerLat.Value - 1.0; maxLat = playerLat.Value + 1.0;
                minLon = playerLon.Value - 1.0; maxLon = playerLon.Value + 1.0;
            }
            else
            {
                return pixels;
            }

            if (minLat > maxLat || minLon > maxLon) return pixels;

            FitBounds(ref minLat, ref maxLat, ref minLon, ref maxLon, MinCourseSpanDeg, 0.22, width / (double)height);
            int padPx = 10, innerW = width - padPx * 2, innerH = height - padPx * 2;
            double lonSpan = maxLon - minLon, latSpan = maxLat - minLat;
            int ToX(double lon) => padPx + (int)Math.Round((lon - minLon) / lonSpan * innerW);
            int ToY(double lat) => padPx + (int)Math.Round((lat - minLat) / latSpan * innerH);

            DrawGrid(pixels, width, height, padPx, minLat, maxLat, minLon, maxLon, ToX, ToY);
            DrawBaseIslands(pixels, width, height, worldKey, minLat, maxLat, minLon, maxLon, latSpan, innerH, ToX, ToY, showSpoilers, worldIslands);

            if (stops != null && stops.Count > 0)
            {
                if (ordered && stops.Count >= 2)
                {
                    for (int i = 0; i < stops.Count - 1; i++)
                        DrawThickLine(pixels, width, height, ToX(stops[i].Lon), ToY(stops[i].Lat), ToX(stops[i + 1].Lon), ToY(stops[i + 1].Lat), 2, 168, 212, 236, 210);
                }
                for (int i = 0; i < stops.Count; i++)
                {
                    int x = ToX(stops[i].Lon), y = ToY(stops[i].Lat);
                    if (i == 0)
                    {
                        FillCircle(pixels, width, height, x, y, 6, 76, 204, 108, 255);
                        DrawCircle(pixels, width, height, x, y, 6, 14, 34, 22, 255);
                    }
                    else if (i == stops.Count - 1)
                    {
                        FillCircle(pixels, width, height, x, y, 6, 230, 74, 62, 255);
                        DrawCircle(pixels, width, height, x, y, 6, 44, 14, 12, 255);
                    }
                    else
                    {
                        FillCircle(pixels, width, height, x, y, 4, 242, 198, 78, 255);
                        DrawCircle(pixels, width, height, x, y, 4, 20, 28, 34, 255);
                    }
                }
            }

            if (playerLat.HasValue && playerLon.HasValue)
            {
                int px = ToX(playerLon.Value), py = ToY(playerLat.Value);
                if (px >= padPx && px <= width - padPx && py >= padPx && py <= height - padPx)
                {
                    FillCircle(pixels, width, height, px, py, 4, 255, 255, 255, 255);
                    DrawCircle(pixels, width, height, px, py, 5, 16, 24, 30, 255);
                }
            }

            return pixels;
        }

        public static byte[] RenderWorld(ChartroomCatalog.WorldDetail world, int width, int height, bool showSpoilers = false, IList<WorldIsland> worldIslands = null)
        {
            var pixels = new byte[width * height * 4];
            FillSeaGradient(pixels, width, height);
            DrawBorder(pixels, width, height, 2, 46, 74, 88, 255);
            if (world == null) return pixels;

            bool isVanilla = string.Equals(world.Key, "vanilla", StringComparison.OrdinalIgnoreCase);
            double minLat = double.MaxValue, maxLat = double.MinValue;
            double minLon = double.MaxValue, maxLon = double.MinValue;

            if (isVanilla)
            {
                foreach (var island in ChartroomCatalog.VanillaIslands)
                {
                    if (!showSpoilers && island.Secret) continue;
                    if (island.Lat < minLat) minLat = island.Lat;
                    if (island.Lat > maxLat) maxLat = island.Lat;
                    if (island.Lon < minLon) minLon = island.Lon;
                    if (island.Lon > maxLon) maxLon = island.Lon;
                }
            }

            ChartroomCatalog.HeatmapLevel heatmap = ChooseHeatmapLevel(world.HeatmapLevels,
                minLat == double.MaxValue ? 5.0 : maxLat - minLat,
                minLon == double.MaxValue ? 5.0 : maxLon - minLon);
            var activeCells = ActiveCells(heatmap, showSpoilers);

            if (heatmap != null)
            {
                foreach (var cell in activeCells)
                {
                    double cLat = (cell.LatIndex + 0.5) * heatmap.CellDegrees;
                    double cLon = (cell.LonIndex + 0.5) * heatmap.CellDegrees;
                    if (cLat < minLat) minLat = cLat;
                    if (cLat > maxLat) maxLat = cLat;
                    if (cLon < minLon) minLon = cLon;
                    if (cLon > maxLon) maxLon = cLon;
                }
            }

            if (minLat == double.MaxValue) return pixels;

            FitBounds(ref minLat, ref maxLat, ref minLon, ref maxLon, MinWorldSpanDeg, 0.14, width / (double)height);
            int padPx = 10, innerW = width - padPx * 2, innerH = height - padPx * 2;
            double lonSpan = maxLon - minLon, latSpan = maxLat - minLat;

            int ToX(double lon) => padPx + (int)Math.Round((lon - minLon) / lonSpan * innerW);
            int ToY(double lat) => padPx + (int)Math.Round((lat - minLat) / latSpan * innerH);

            DrawGrid(pixels, width, height, padPx, minLat, maxLat, minLon, maxLon, ToX, ToY);
            DrawBaseIslands(pixels, width, height, world.Key, minLat, maxLat, minLon, maxLon, latSpan, innerH, ToX, ToY, showSpoilers, worldIslands);

            if (heatmap != null && activeCells.Count > 0)
                DrawSmoothHeatmap(pixels, width, height, padPx, heatmap.CellDegrees, activeCells, minLat, minLon, latSpan, lonSpan, innerW, innerH);

            return pixels;
        }

        private static List<ChartroomCatalog.HeatmapCell> ActiveCells(ChartroomCatalog.HeatmapLevel level, bool showSpoilers)
        {
            if (level == null) return new List<ChartroomCatalog.HeatmapCell>();
            if (!showSpoilers || level.SpoilerCells.Count == 0) return level.Cells;
            var combined = new List<ChartroomCatalog.HeatmapCell>(level.Cells.Count + level.SpoilerCells.Count);
            combined.AddRange(level.Cells);
            combined.AddRange(level.SpoilerCells);
            return combined;
        }

        private static void FitBounds(ref double minLat, ref double maxLat, ref double minLon, ref double maxLon, double minSpan, double margin, double aspect)
        {
            double cLat = (minLat + maxLat) * 0.5;
            double cLon = (minLon + maxLon) * 0.5;
            double spanLat = Math.Max(minSpan, maxLat - minLat);
            double spanLon = Math.Max(minSpan, maxLon - minLon);
            spanLat *= 1.0 + margin * 2.0;
            spanLon *= 1.0 + margin * 2.0;
            if (spanLon / spanLat < aspect) spanLon = spanLat * aspect;
            else spanLat = spanLon / aspect;
            minLat = cLat - spanLat * 0.5;
            maxLat = cLat + spanLat * 0.5;
            minLon = cLon - spanLon * 0.5;
            maxLon = cLon + spanLon * 0.5;
        }

        private static void FillSeaGradient(byte[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                double t = y / (double)Math.Max(1, h - 1);
                byte r = (byte)Math.Round(9 + (15 - 9) * t);
                byte g = (byte)Math.Round(24 + (38 - 24) * t);
                byte b = (byte)Math.Round(34 + (50 - 34) * t);
                int row = y * w * 4;
                for (int x = 0; x < w; x++)
                {
                    int idx = row + x * 4;
                    pixels[idx] = r; pixels[idx + 1] = g; pixels[idx + 2] = b; pixels[idx + 3] = 255;
                }
            }
        }

        private static void DrawGrid(byte[] pixels, int w, int h, int padPx, double minLat, double maxLat, double minLon, double maxLon, Func<double, int> toX, Func<double, int> toY)
        {
            double gridStep = ChooseGridStep(Math.Max(maxLat - minLat, maxLon - minLon));
            for (double lat = Math.Ceiling(minLat / gridStep) * gridStep; lat <= maxLat; lat += gridStep)
                DrawLine(pixels, w, h, padPx, toY(lat), w - padPx, toY(lat), 56, 86, 102, 75);
            for (double lon = Math.Ceiling(minLon / gridStep) * gridStep; lon <= maxLon; lon += gridStep)
                DrawLine(pixels, w, h, toX(lon), padPx, toX(lon), h - padPx, 56, 86, 102, 75);
        }

        /// <summary>
        /// Unified island layer shared by every chart preview: draws exact coastline polygons in both vanilla
        /// Sailwind and Scrambled Seas worlds (translated to each island's scrambled coordinates).
        /// </summary>
        private static void DrawBaseIslands(
            byte[] pixels, int w, int h, string worldKey,
            double minLat, double maxLat, double minLon, double maxLon,
            double latSpan, int innerH, Func<double, int> toX, Func<double, int> toY,
            bool showSpoilers, IList<WorldIsland> worldIslands)
        {
            var xs = new List<int>(32);
            var ys = new List<int>(32);
            var nodes = new List<int>(16);

            if (string.Equals(worldKey, "vanilla", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var shape in VanillaIslandShapes.All)
                {
                    if (!showSpoilers && shape.Secret) continue;
                    if (shape.Lat < minLat - 0.6 || shape.Lat > maxLat + 0.6 || shape.Lon < minLon - 0.6 || shape.Lon > maxLon + 0.6) continue;
                    DrawIslandPolygon(pixels, w, h, shape.Lat, shape.Lon, shape.Ring, toX, toY, xs, ys, nodes);
                }
                return;
            }
            if (worldIslands == null || worldIslands.Count == 0) return;
            foreach (var isl in worldIslands)
            {
                if (!showSpoilers && isl.Secret) continue;
                if (isl.Lat < minLat - 0.6 || isl.Lat > maxLat + 0.6 || isl.Lon < minLon - 0.6 || isl.Lon > maxLon + 0.6) continue;
                if (ShapesByIslandNumber.TryGetValue(isl.IslandNumber, out var shapes))
                {
                    foreach (var shape in shapes)
                        DrawIslandPolygon(pixels, w, h, isl.Lat, isl.Lon, shape.Ring, toX, toY, xs, ys, nodes);
                }
            }
        }

        private static void DrawVanillaIslands(byte[] pixels, int w, int h, double minLat, double maxLat, double minLon, double maxLon, double latSpan, int innerH, Func<double, int> toX, Func<double, int> toY, bool showSpoilers)
        {
            DrawBaseIslands(pixels, w, h, "vanilla", minLat, maxLat, minLon, maxLon, latSpan, innerH, toX, toY, showSpoilers, null);
        }

        private static void DrawIslandPolygon(
            byte[] pixels, int w, int h, double centerLat, double centerLon, float[] ring,
            Func<double, int> toX, Func<double, int> toY, List<int> xs, List<int> ys, List<int> nodes)
        {
            int count = ring.Length / 2;
            if (count < 3) return;

            xs.Clear();
            ys.Clear();
            int minY = h, maxY = -1, minX = w, maxX = -1;
            for (int i = 0; i < count; i++)
            {
                int px = toX(centerLon + ring[i * 2]);
                int py = toY(centerLat + ring[i * 2 + 1]);
                xs.Add(px);
                ys.Add(py);
                if (px < minX) minX = px;
                if (px > maxX) maxX = px;
                if (py < minY) minY = py;
                if (py > maxY) maxY = py;
            }

            if (maxX < 0 || minX >= w || maxY < 0 || minY >= h) return;

            // Tiny island at wide zoom: draw a crisp 2px land speck so it never disappears.
            if (maxX - minX <= 2 && maxY - minY <= 2)
            {
                FillCircle(pixels, w, h, (minX + maxX) / 2, (minY + maxY) / 2, 1, 170, 176, 144, 240);
                return;
            }

            // Scanline polygon fill.
            int yStart = Math.Max(0, minY);
            int yEnd = Math.Min(h - 1, maxY);
            for (int y = yStart; y <= yEnd; y++)
            {
                nodes.Clear();
                int j = count - 1;
                for (int i = 0; i < count; i++)
                {
                    int yi = ys[i], yj = ys[j];
                    if ((yi < y && yj >= y) || (yj < y && yi >= y))
                    {
                        int xInt = xs[i] + (int)Math.Round((y - yi) * (double)(xs[j] - xs[i]) / (yj - yi));
                        nodes.Add(xInt);
                    }
                    j = i;
                }
                nodes.Sort();
                for (int i = 0; i + 1 < nodes.Count; i += 2)
                {
                    int x0 = Math.Max(0, nodes[i]);
                    int x1 = Math.Min(w - 1, nodes[i + 1]);
                    for (int x = x0; x <= x1; x++)
                        BlendPixel(pixels, w, h, x, y, 148, 154, 122, 245);
                }
            }

            // Crisp coastline outline.
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                DrawLine(pixels, w, h, xs[i], ys[i], xs[next], ys[next], 204, 212, 180, 210);
            }
        }

        /// <summary>Renders a weathered nautical vanilla-overview chart for the physical harbor board before a race/world is pinned.</summary>
        public static byte[] RenderDefaultBoardChart(int width, int height)
        {
            var dummy = new ChartroomCatalog.WorldDetail { Key = "vanilla", Name = "Vanilla Sailwind" };
            return RenderWorld(dummy, width, height);
        }

        // Smooth Gaussian density field matching Chartroom Voyages' cold-blue -> violet -> amber -> hot-red heat ramp.
        private static void DrawSmoothHeatmap(
            byte[] pixels, int w, int h, int padPx,
            double cellDegrees,
            List<ChartroomCatalog.HeatmapCell> cells,
            double minLat, double minLon, double latSpan, double lonSpan, int innerW, int innerH)
        {
            int fw = Math.Max(32, w / 2);
            int fh = Math.Max(24, h / 2);
            var field = new float[fw * fh];

            double spacingPx = Math.Max(1.0, cellDegrees / latSpan * innerH * 0.5);
            double sigma = Math.Max(2.2, Math.Min(7.0, spacingPx * 0.85));
            int reach = Math.Min(18, (int)Math.Ceiling(sigma * 2.8));
            int kSize = reach * 2 + 1;
            var kernel = new float[kSize * kSize];
            double inv2s2 = 1.0 / (2.0 * sigma * sigma);
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                    kernel[(dy + reach) * kSize + (dx + reach)] = (float)Math.Exp(-(dx * dx + dy * dy) * inv2s2);

            float maxVal = 0f;
            foreach (var cell in cells)
            {
                double cLon = (cell.LonIndex + 0.5) * cellDegrees;
                double cLat = (cell.LatIndex + 0.5) * cellDegrees;
                int cx = (int)Math.Round((padPx + (cLon - minLon) / lonSpan * innerW) * 0.5);
                int cy = (int)Math.Round((padPx + (cLat - minLat) / latSpan * innerH) * 0.5);
                if (cx < -reach || cy < -reach || cx >= fw + reach || cy >= fh + reach) continue;
                float weight = cell.Count;
                for (int dy = -reach; dy <= reach; dy++)
                {
                    int py = cy + dy;
                    if (py < 0 || py >= fh) continue;
                    int kRow = (dy + reach) * kSize + reach;
                    int fRow = py * fw;
                    for (int dx = -reach; dx <= reach; dx++)
                    {
                        int px = cx + dx;
                        if (px < 0 || px >= fw) continue;
                        float v = field[fRow + px] + weight * kernel[kRow + dx];
                        field[fRow + px] = v;
                        if (v > maxVal) maxVal = v;
                    }
                }
            }

            if (maxVal <= 1e-4f) return;
            double logMax = Math.Log(1.0 + maxVal);

            for (int y = padPx; y < h - padPx; y++)
            {
                int fy = Math.Min(fh - 1, y / 2);
                int fRow = fy * fw;
                for (int x = padPx; x < w - padPx; x++)
                {
                    int fx = Math.Min(fw - 1, x / 2);
                    float v = field[fRow + fx];
                    if (v < maxVal * 0.04f) continue;
                    double t = Math.Min(1.0, Math.Log(1.0 + v) / logMax);
                    HeatColor(t, out byte r, out byte g, out byte b);
                    byte a = (byte)Math.Round(Math.Min(215.0, 70.0 + 145.0 * t));
                    BlendPixel(pixels, w, h, x, y, r, g, b, a);
                }
            }
        }

        private static void HeatColor(double t, out byte r, out byte g, out byte b)
        {
            // Cold blue -> violet -> warm amber -> hot red
            if (t < 0.35)
            {
                double u = t / 0.35;
                r = Lerp(64, 154, u); g = Lerp(116, 78, u); b = Lerp(232, 224, u);
            }
            else if (t < 0.72)
            {
                double u = (t - 0.35) / 0.37;
                r = Lerp(154, 240, u); g = Lerp(78, 154, u); b = Lerp(224, 58, u);
            }
            else
            {
                double u = (t - 0.72) / 0.28;
                r = Lerp(240, 238, u); g = Lerp(154, 62, u); b = Lerp(58, 48, u);
            }
        }

        private static byte Lerp(int a, int b, double u) => (byte)Math.Round(a + (b - a) * u);

        private static List<ChartroomCatalog.CoursePlace> CollectRoutePlaces(ChartroomCatalog.CourseBoard board)
        {
            var list = new List<ChartroomCatalog.CoursePlace>();
            if (board.Start != null) list.Add(board.Start);
            list.AddRange(board.Checkpoints);
            if (board.Finish != null) list.Add(board.Finish);
            return list;
        }

        private static ChartroomCatalog.HeatmapLevel ChooseHeatmapLevel(List<ChartroomCatalog.HeatmapLevel> levels, double latSpan, double lonSpan)
        {
            if (levels == null || levels.Count == 0) return null;
            double maxSpan = Math.Max(latSpan, lonSpan);
            ChartroomCatalog.HeatmapLevel best = levels[0];
            foreach (var level in levels)
            {
                if (maxSpan <= 3.5 && level.CellDegrees < best.CellDegrees) best = level;
                else if (maxSpan > 3.5 && level.CellDegrees > best.CellDegrees) best = level;
            }
            return best;
        }

        private static double ChooseGridStep(double span)
        {
            if (span <= 0.8) return 0.1;
            if (span <= 2.5) return 0.5;
            if (span <= 8.0) return 1.0;
            return 2.0;
        }

        private static void DrawBorder(byte[] pixels, int w, int h, int thickness, byte r, byte g, byte b, byte a)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (x < thickness || x >= w - thickness || y < thickness || y >= h - thickness)
                        BlendPixel(pixels, w, h, x, y, r, g, b, a);
        }

        private static void FillCircle(byte[] pixels, int w, int h, int cx, int cy, int radius, byte r, byte g, byte b, byte a)
        {
            int r2 = radius * radius;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                    if (dx * dx + dy * dy <= r2)
                        BlendPixel(pixels, w, h, cx + dx, cy + dy, r, g, b, a);
        }

        private static void DrawCircle(byte[] pixels, int w, int h, int cx, int cy, int radius, byte r, byte g, byte b, byte a)
        {
            int outer = radius * radius;
            int inner = Math.Max(0, (radius - 1) * (radius - 1));
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 <= outer && d2 >= inner)
                        BlendPixel(pixels, w, h, cx + dx, cy + dy, r, g, b, a);
                }
        }

        private static void DrawThickLine(byte[] pixels, int w, int h, int x0, int y0, int x1, int y1, int thickness, byte r, byte g, byte b, byte a)
        {
            int steps = Math.Max(1, Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)));
            int rad = Math.Max(0, thickness / 2);
            for (int i = 0; i <= steps; i++)
            {
                int x = x0 + (x1 - x0) * i / steps;
                int y = y0 + (y1 - y0) * i / steps;
                for (int dy = -rad; dy <= rad; dy++)
                    for (int dx = -rad; dx <= rad; dx++)
                        BlendPixel(pixels, w, h, x + dx, y + dy, r, g, b, a);
            }
        }

        private static void DrawLine(byte[] pixels, int w, int h, int x0, int y0, int x1, int y1, byte r, byte g, byte b, byte a) =>
            DrawThickLine(pixels, w, h, x0, y0, x1, y1, 1, r, g, b, a);

        private static void BlendPixel(byte[] pixels, int w, int h, int x, int y, byte r, byte g, byte b, byte a)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return;
            int idx = (y * w + x) * 4;
            if (a == 255)
            {
                pixels[idx] = r; pixels[idx + 1] = g; pixels[idx + 2] = b; pixels[idx + 3] = 255;
                return;
            }
            int inv = 255 - a;
            pixels[idx] = (byte)((r * a + pixels[idx] * inv) / 255);
            pixels[idx + 1] = (byte)((g * a + pixels[idx + 1] * inv) / 255);
            pixels[idx + 2] = (byte)((b * a + pixels[idx + 2] * inv) / 255);
            pixels[idx + 3] = 255;
        }
    }
}
