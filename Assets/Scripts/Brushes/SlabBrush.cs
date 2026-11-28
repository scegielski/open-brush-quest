// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using UnityEngine;

namespace TiltBrush
{
    public sealed class SlabBrush : GeometryBrush
    {
        internal const string BrushName = "Slab";
        internal const int DefaultWidthHalfInches = 96;
        internal const int DefaultGridHalfInches = 12;
        internal const int MinWidthHalfInches = 1;
        internal const int MaxWidthHalfInches = 960;
        internal const int MinGridHalfInches = 1;
        internal const int MaxGridHalfInches = 240;

        private const float kMinSegmentLength = 1e-5f;

        private readonly List<Knot> m_Path = new();
        private readonly List<double> m_PathDistances = new();
        private Vector3[] m_PosedVertices = Array.Empty<Vector3>();
        private Vector3[] m_Normals = Array.Empty<Vector3>();
        private Vector4[] m_Tangents = Array.Empty<Vector4>();
        private float[] m_BaseHeights = Array.Empty<float>();
        private float[] m_Offsets = Array.Empty<float>();
        private Bounds[] m_RowBounds = Array.Empty<Bounds>();
        private Color32[] m_RowColors = Array.Empty<Color32>();
        private float[] m_RowDistances = Array.Empty<float>();
        private Bounds m_Bounds;
        private Mesh m_Mesh;
        private MeshRenderer m_Renderer;
        private Material m_SurfaceMaterial;
        private Material m_SelectedSurfaceMaterial;
        private bool m_Closed;
        private int m_Segments;

        internal SlabDimensions? PreviewDimensions { get; set; }
        internal bool? PreviewClosedSweep { get; set; }
        internal int Rows { get; private set; }
        internal int Columns { get; private set; }
        internal int VertexCount => Rows * Columns;
        private int RenderVertexCount => (Rows + (m_Closed ? 1 : 0)) * Columns;

        public SlabBrush() : base(bCanBatch: false, upperBoundVertsPerKnot: 0,
            bDoubleSided: false, bSmoothPositions: false) { }

        internal static bool IsSlab(BrushDescriptor descriptor) => descriptor?.m_DurableName == BrushName;

        internal static SlabDimensions ClampDimensions(SlabDimensions dimensions) => new()
        {
            WidthHalfInches = Mathf.Clamp(dimensions.WidthHalfInches == 0 ? DefaultWidthHalfInches :
                dimensions.WidthHalfInches, MinWidthHalfInches, MaxWidthHalfInches),
            GridHalfInches = Mathf.Clamp(dimensions.GridHalfInches == 0 ? DefaultGridHalfInches :
                dimensions.GridHalfInches, MinGridHalfInches, MaxGridHalfInches)
        };

        internal static bool ExceedsBudget(IReadOnlyList<PointerManager.ControlPoint> points,
            SlabDimensions dimensions, float brushScale, bool closed)
        {
            if (points == null || points.Count < 2)
                return false;
            dimensions = ClampDimensions(dimensions);
            float grid = dimensions.GridHalfInches * 0.5f * TransitionBrush.UnitsPerInch * brushScale;
            if (!float.IsFinite(grid) || grid <= 0f)
                return true;

            double distance = 0;
            Vector3 previous = points[0].m_Pos;
            for (int i = 1; i < points.Count; i++)
            {
                float segment = Vector3.Distance(previous, points[i].m_Pos);
                if (!float.IsFinite(segment))
                    return true;
                if (segment <= kMinSegmentLength)
                    continue;
                distance += segment;
                previous = points[i].m_Pos;
            }
            return (RowIntervalCount(distance, grid, closed) + 1) * ColumnCount(dimensions) >
                SlabSculptData.MaxVertices;
        }

        public override GeometryPool.VertexLayout GetVertexLayout(BrushDescriptor desc) => new()
        {
            bUseNormals = true,
            bUseColors = true,
            bUseTangents = true,
            uv0Size = 2,
            uv0Semantic = GeometryPool.Semantic.XyIsUv,
            uv1Size = 4,
            uv1Semantic = GeometryPool.Semantic.XyIsUv
        };

        protected override void InitBrush(BrushDescriptor desc, TrTransform localPointerXf)
        {
            base.InitBrush(desc, localPointerXf);
            m_geometry.Layout = GetVertexLayout(desc);
            m_Mesh = GetComponent<MeshFilter>().sharedMesh;
            m_Renderer = GetComponent<MeshRenderer>();
            m_SurfaceMaterial = m_Renderer.sharedMaterial;
            UpdateSelectionMaterial();
        }

        private void OnTransformParentChanged() => UpdateSelectionMaterial();

        private void UpdateSelectionMaterial()
        {
            if (m_SurfaceMaterial == null)
                return;

            var scene = App.Instance != null ? App.Scene : null;
            var selection = scene != null ? scene.SelectionCanvas : null;
            if (selection == null || transform.parent != selection.transform)
            {
                m_Renderer.sharedMaterial = m_SurfaceMaterial;
                return;
            }

            if (m_SelectedSurfaceMaterial == null)
            {
                m_SelectedSurfaceMaterial = new Material(m_SurfaceMaterial);
                m_SelectedSurfaceMaterial.EnableKeyword("SELECTION_ON");
            }
            m_Renderer.sharedMaterial = m_SelectedSurfaceMaterial;
        }

        private void OnDestroy()
        {
            if (m_geometry != null)
            {
                GeometryPool.Free(m_geometry);
                m_geometry = null;
            }
            if (m_Mesh != null && Application.isPlaying)
                Destroy(m_Mesh);
            if (m_SelectedSurfaceMaterial != null)
            {
                if (Application.isPlaying)
                    Destroy(m_SelectedSurfaceMaterial);
                else
                    DestroyImmediate(m_SelectedSurfaceMaterial);
            }
        }

        protected override bool ForceAllKnots => true;
        public override float GetSpawnInterval(float pressure01) => kMinSegmentLength;
        public override bool IsOutOfVerts() => false;
        public override bool ShouldCurrentLineEnd() => false;

        protected override void ControlPointsChanged(int firstChanged)
        {
            m_geometry.NumVerts = 0;
            m_geometry.m_Tris.SetCount(0);
            Rows = 0;
            Columns = 0;
            if (m_PreviewMode)
                return;

            bool closed = PreviewClosedSweep ??
                (m_StrokeData != null && SplineCurve.IsClosed(m_StrokeData));
            if (!CollectPath(closed))
                return;

            var dimensions = ClampDimensions(PreviewDimensions ?? m_StrokeData?.m_SlabDimensions ?? default);
            float width = dimensions.WidthHalfInches * 0.5f * TransitionBrush.UnitsPerInch * POINTER_TO_LOCAL;
            float grid = dimensions.GridHalfInches * 0.5f * TransitionBrush.UnitsPerInch * POINTER_TO_LOCAL;
            if (!float.IsFinite(width) || !float.IsFinite(grid) || grid <= 0f)
                return;

            double length = m_PathDistances[m_PathDistances.Count - 1];
            int columns = ColumnCount(dimensions);
            double rowIntervals = RowIntervalCount(length, grid, closed);
            if ((rowIntervals + 1) * columns > SlabSculptData.MaxVertices)
                return;

            m_Closed = closed;
            m_Segments = (int)rowIntervals;
            Columns = columns;
            Rows = closed ? m_Segments : m_Segments + 1;
            EnsureBuffers();
            BuildGrid(width, grid, length);
            LoadOffsets(m_StrokeData?.m_SlabSculpt);
            UpdatePositionsAndNormals();
            m_geometry.NumVerts = RenderVertexCount;
            float repeat = TransitionBrush.kConcreteRepeat;
            float repeatsPerUnit = closed
                ? 2f * Mathf.Max(1, Mathf.RoundToInt((float)length / (2f * repeat))) / (float)length
                : 1f / repeat;
            for (int row = 0; row <= m_Segments; row++)
            {
                float u = m_RowDistances[row] * repeatsPerUnit;
                for (int column = 0; column < Columns; column++)
                {
                    int index = row * Columns + column;
                    SetVert(0, index, m_PosedVertices[index], m_Normals[index], m_RowColors[row % Rows], 1f);
                    float across = column == Columns - 1 ? width : column * grid;
                    SetUv0(0, index, new Vector2(u, across / repeat));
                    SetUv1(0, index, new Vector4(1f, 0f, 0f, 0f)); // Concrete deck region.
                    m_geometry.m_Tangents[index] = m_Tangents[index];
                }
            }
            BuildTriangles();
        }

        private static int ColumnCount(SlabDimensions dimensions) =>
            (dimensions.WidthHalfInches + dimensions.GridHalfInches - 1) / dimensions.GridHalfInches + 1;

        private static double RowIntervalCount(double length, float grid, bool closed) =>
            Math.Max(closed ? 3 : 1, Math.Ceiling(length / grid - 1e-5));

        private bool CollectPath(bool closed)
        {
            m_Path.Clear();
            m_PathDistances.Clear();
            if (m_knots.Count == 0)
                return false;

            m_Path.Add(m_knots[0]);
            m_PathDistances.Add(0);
            double distance = 0;
            for (int i = 1; i < m_knots.Count; i++)
            {
                float segmentLength = Vector3.Distance(m_Path[m_Path.Count - 1].point.m_Pos, m_knots[i].point.m_Pos);
                if (!float.IsFinite(segmentLength))
                    return false;
                if (segmentLength <= kMinSegmentLength)
                    continue;
                distance += segmentLength;
                m_Path.Add(m_knots[i]);
                m_PathDistances.Add(distance);
            }

            if (!closed)
                return m_Path.Count >= 2;
            if (Vector3.Distance(m_Path[0].point.m_Pos, m_Path[m_Path.Count - 1].point.m_Pos) > kMinSegmentLength)
                return false; // A saved closed spline can be played back one piece at a time.
            return m_Path.Count >= 4;
        }

        private void EnsureBuffers()
        {
            if (m_PosedVertices.Length < RenderVertexCount)
            {
                int size = Mathf.Min(SlabSculptData.MaxVertices, Mathf.NextPowerOfTwo(RenderVertexCount));
                Array.Resize(ref m_PosedVertices, size);
                Array.Resize(ref m_Normals, size);
                Array.Resize(ref m_Tangents, size);
                Array.Resize(ref m_BaseHeights, size);
                Array.Resize(ref m_Offsets, size);
            }
            if (m_RowBounds.Length < m_Segments)
                Array.Resize(ref m_RowBounds, Mathf.NextPowerOfTwo(m_Segments));
            if (m_RowColors.Length < Rows)
                Array.Resize(ref m_RowColors, Mathf.NextPowerOfTwo(Rows));
            if (m_RowDistances.Length <= m_Segments)
                Array.Resize(ref m_RowDistances, Mathf.NextPowerOfTwo(m_Segments + 1));
        }

        private Vector3 PathTangent(int index)
        {
            int last = m_Path.Count - 1;
            int previous = index == 0 && m_Closed ? last - 1 : Mathf.Max(0, index - 1);
            int next = index == last && m_Closed ? 1 : Mathf.Min(last, index + 1);
            Vector3 center = m_Path[index].point.m_Pos;
            Vector3 incoming = center - m_Path[previous].point.m_Pos;
            Vector3 outgoing = m_Path[next].point.m_Pos - center;
            incoming.y = 0f;
            outgoing.y = 0f;
            Vector3 tangent = incoming.normalized + outgoing.normalized;
            return tangent.sqrMagnitude > 1e-6f ? tangent.normalized : outgoing.normalized;
        }

        private void BuildGrid(float width, float grid, double length)
        {
            int segment = 1;
            Vector3 lastAcross = Vector3.right;
            // A closed loop shorter than two cells needs at least three distinct
            // perimeter stations to enclose a surface.
            double rowSpacing = m_Closed && length <= 2 * grid ? length / 3 : grid;
            m_RowDistances[m_Segments] = (float)length;
            for (int row = 0; row < Rows; row++)
            {
                double distance = row == m_Segments ? length : Math.Min(length, row * rowSpacing);
                m_RowDistances[row] = (float)distance;
                while (segment < m_Path.Count - 1 && m_PathDistances[segment] < distance)
                    segment++;
                int previous = segment - 1;
                float t = (float)((distance - m_PathDistances[previous]) /
                    (m_PathDistances[segment] - m_PathDistances[previous]));
                Vector3 center = Vector3.Lerp(m_Path[previous].point.m_Pos, m_Path[segment].point.m_Pos, t);
                Vector3 tangent = Vector3.Lerp(PathTangent(previous), PathTangent(segment), t);
                if (tangent.sqrMagnitude <= 1e-6f)
                {
                    tangent = m_Path[segment].point.m_Pos - m_Path[previous].point.m_Pos;
                    tangent.y = 0f;
                }
                if (tangent.sqrMagnitude > 1e-6f)
                    lastAcross = Vector3.Cross(Vector3.up, tangent.normalized);
                m_RowColors[row] = Color32.Lerp(m_Path[previous].color, m_Path[segment].color, t);

                for (int column = 0; column < Columns; column++)
                {
                    float distanceAcross = column == Columns - 1 ? width : column * grid;
                    int index = row * Columns + column;
                    m_PosedVertices[index] = center + lastAcross * (distanceAcross - width * 0.5f);
                    m_BaseHeights[index] = center.y;
                }
            }
        }

        private void BuildTriangles()
        {
            m_geometry.m_Tris.SetCount(m_Segments * (Columns - 1) * 6);
            int triangle = 0;
            for (int row = 0; row < m_Segments; row++)
            {
                for (int column = 0; column < Columns - 1; column++)
                {
                    int a = row * Columns + column;
                    int b = a + Columns;
                    m_geometry.m_Tris[triangle++] = a;
                    m_geometry.m_Tris[triangle++] = b;
                    m_geometry.m_Tris[triangle++] = a + 1;
                    m_geometry.m_Tris[triangle++] = a + 1;
                    m_geometry.m_Tris[triangle++] = b;
                    m_geometry.m_Tris[triangle++] = b + 1;
                }
            }
        }

        internal Vector3 GetVertex(int index) => m_PosedVertices[index];

        internal float[] CopySculptHeights()
        {
            var heights = new float[VertexCount];
            Array.Copy(m_Offsets, heights, heights.Length);
            return heights;
        }

        internal void ApplyStoredSculptHeights(SlabSculptData data)
        {
            if (VertexCount == 0)
                return;
            LoadOffsets(data);
            UploadSculpt();
        }

        internal void ApplySculptHeights(float[] offsets)
        {
            if (VertexCount == 0 || offsets?.Length != VertexCount)
                return;
            Array.Copy(offsets, m_Offsets, VertexCount);
            UploadSculpt();
        }

        private void LoadOffsets(SlabSculptData data)
        {
            Array.Clear(m_Offsets, 0, VertexCount);
            if (data == null || !data.HasValidShape)
                return;
            if (data.Rows == Rows && data.Columns == Columns)
            {
                Array.Copy(data.Heights, m_Offsets, VertexCount);
                return;
            }
            for (int row = 0; row < Rows; row++)
            {
                float sourceRow = row * (data.Rows - 1f) / (Rows - 1f);
                int lowRow = Mathf.FloorToInt(sourceRow);
                int highRow = Mathf.Min(lowRow + 1, data.Rows - 1);
                for (int column = 0; column < Columns; column++)
                {
                    float sourceColumn = column * (data.Columns - 1f) / (Columns - 1f);
                    int lowColumn = Mathf.FloorToInt(sourceColumn);
                    int highColumn = Mathf.Min(lowColumn + 1, data.Columns - 1);
                    float t = sourceColumn - lowColumn;
                    float low = Mathf.Lerp(data.Heights[lowRow * data.Columns + lowColumn],
                        data.Heights[lowRow * data.Columns + highColumn], t);
                    float high = Mathf.Lerp(data.Heights[highRow * data.Columns + lowColumn],
                        data.Heights[highRow * data.Columns + highColumn], t);
                    m_Offsets[row * Columns + column] = Mathf.Lerp(low, high, sourceRow - lowRow);
                }
            }
        }

        private void UploadSculpt()
        {
            UpdatePositionsAndNormals();
            m_Mesh.SetVertices(m_PosedVertices, 0, RenderVertexCount);
            m_Mesh.SetNormals(m_Normals, 0, RenderVertexCount);
            m_Mesh.SetTangents(m_Tangents, 0, RenderVertexCount);
            m_Mesh.bounds = m_Bounds;
        }

        private void UpdatePositionsAndNormals()
        {
            m_Bounds = new Bounds(m_PosedVertices[0], Vector3.zero);
            for (int i = 0; i < VertexCount; i++)
            {
                if (!float.IsFinite(m_Offsets[i]))
                    m_Offsets[i] = 0f;
                m_PosedVertices[i].y = m_BaseHeights[i] + m_Offsets[i];
                m_Bounds.Encapsulate(m_PosedVertices[i]);
            }

            for (int row = 0; row < Rows; row++)
            {
                int previous = row == 0 && m_Closed ? Rows - 1 : Mathf.Max(0, row - 1);
                int next = row == Rows - 1 && m_Closed ? 0 : Mathf.Min(Rows - 1, row + 1);
                for (int column = 0; column < Columns; column++)
                {
                    int low = Mathf.Max(0, column - 1);
                    int high = Mathf.Min(Columns - 1, column + 1);
                    Vector3 along = m_PosedVertices[next * Columns + column] -
                        m_PosedVertices[previous * Columns + column];
                    Vector3 across = m_PosedVertices[row * Columns + high] - m_PosedVertices[row * Columns + low];
                    Vector3 normal = Vector3.Cross(along, across).normalized;
                    Vector3 tangent = along.normalized;
                    int index = row * Columns + column;
                    m_Normals[index] = normal == Vector3.zero ? Vector3.up : normal;
                    if (tangent == Vector3.zero)
                        tangent = Vector3.Cross(across, m_Normals[index]).normalized;
                    m_Tangents[index] = new Vector4(tangent.x, tangent.y, tangent.z, 1f);
                }
            }

            if (m_Closed)
            {
                // Duplicate the seam for UVs, while sculpting just one shared row.
                Array.Copy(m_PosedVertices, 0, m_PosedVertices, VertexCount, Columns);
                Array.Copy(m_Normals, 0, m_Normals, VertexCount, Columns);
                Array.Copy(m_Tangents, 0, m_Tangents, VertexCount, Columns);
            }
            for (int row = 0; row < m_Segments; row++)
            {
                int start = row * Columns;
                var bounds = new Bounds(m_PosedVertices[start], Vector3.zero);
                for (int i = start + 1; i < start + 2 * Columns; i++)
                    bounds.Encapsulate(m_PosedVertices[i]);
                m_RowBounds[row] = bounds;
            }
        }

        internal bool Raycast(Ray worldRay, float maxDistance, out Vector3 worldHit)
        {
            worldHit = default;
            if (VertexCount == 0)
                return false;
            Vector3 localDirection = transform.InverseTransformVector(worldRay.direction);
            var ray = new Ray(transform.InverseTransformPoint(worldRay.origin), localDirection);
            float bestDistance = maxDistance * localDirection.magnitude;
            if (!m_Bounds.IntersectRay(ray, out float boundsDistance) || boundsDistance > bestDistance)
                return false;

            bool hit = false;
            for (int row = 0; row < m_Segments; row++)
            {
                if (!m_RowBounds[row].IntersectRay(ray, out boundsDistance) || boundsDistance > bestDistance)
                    continue;
                for (int column = 0; column < Columns - 1; column++)
                {
                    int a = row * Columns + column;
                    int b = a + Columns;
                    hit |= IntersectTriangle(ray, m_PosedVertices[a], m_PosedVertices[b],
                        m_PosedVertices[a + 1], ref bestDistance);
                    hit |= IntersectTriangle(ray, m_PosedVertices[a + 1], m_PosedVertices[b],
                        m_PosedVertices[b + 1], ref bestDistance);
                }
            }
            if (hit)
                worldHit = transform.TransformPoint(ray.GetPoint(bestDistance));
            return hit;
        }

        private static bool IntersectTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, ref float bestDistance)
        {
            Vector3 ab = b - a;
            Vector3 ac = c - a;
            Vector3 p = Vector3.Cross(ray.direction, ac);
            float determinant = Vector3.Dot(ab, p);
            if (Mathf.Abs(determinant) < 1e-8f)
                return false;
            float inverse = 1f / determinant;
            Vector3 fromA = ray.origin - a;
            float u = Vector3.Dot(fromA, p) * inverse;
            if (u < 0f || u > 1f)
                return false;
            Vector3 q = Vector3.Cross(fromA, ab);
            float v = Vector3.Dot(ray.direction, q) * inverse;
            if (v < 0f || u + v > 1f)
                return false;
            float distance = Vector3.Dot(ac, q) * inverse;
            if (distance < 0f || distance >= bestDistance)
                return false;
            bestDistance = distance;
            return true;
        }

        internal bool IntersectsSphere(Vector3 worldCenter, float worldRadius)
        {
            if (VertexCount == 0)
                return false;

            Vector3 center = transform.InverseTransformPoint(worldCenter);
            float radiusSquared = transform.InverseTransformVector(Vector3.up * worldRadius).sqrMagnitude;
            if (m_Bounds.SqrDistance(center) > radiusSquared)
                return false;

            for (int row = 0; row < m_Segments; row++)
            {
                if (m_RowBounds[row].SqrDistance(center) > radiusSquared)
                    continue;
                for (int column = 0; column < Columns - 1; column++)
                {
                    int a = row * Columns + column;
                    int b = a + Columns;
                    if (SphereTouchesTriangle(center, radiusSquared, m_PosedVertices[a], m_PosedVertices[b],
                            m_PosedVertices[a + 1]) ||
                        SphereTouchesTriangle(center, radiusSquared, m_PosedVertices[a + 1], m_PosedVertices[b],
                            m_PosedVertices[b + 1]))
                        return true;
                }
            }
            return false;
        }

        private static bool SphereTouchesTriangle(Vector3 center, float radiusSquared,
            Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a;
            Vector3 bc = c - b;
            Vector3 ca = a - c;
            Vector3 normal = Vector3.Cross(ab, bc);
            float normalSquared = normal.sqrMagnitude;
            float distance = Vector3.Dot(center - a, normal);
            if (distance * distance > radiusSquared * normalSquared)
                return false;
            if (normalSquared > 0f &&
                Vector3.Dot(Vector3.Cross(ab, center - a), normal) >= 0f &&
                Vector3.Dot(Vector3.Cross(bc, center - b), normal) >= 0f &&
                Vector3.Dot(Vector3.Cross(ca, center - c), normal) >= 0f)
                return true;

            return SegmentDistanceSquared(center - a, ab) <= radiusSquared ||
                   SegmentDistanceSquared(center - b, bc) <= radiusSquared ||
                   SegmentDistanceSquared(center - c, ca) <= radiusSquared;
        }

        private static float SegmentDistanceSquared(Vector3 offset, Vector3 edge)
        {
            float lengthSquared = edge.sqrMagnitude;
            float along = lengthSquared > 0f ? Mathf.Clamp01(Vector3.Dot(offset, edge) / lengthSquared) : 0f;
            return (offset - along * edge).sqrMagnitude;
        }
    }
}
