using NUnit.Framework;
using UnityEngine;

namespace TiltBrush
{
    internal class TestBowlFloorMesh
    {
        [Test]
        public void ConcaveOpeningUsesWorldCoordinatesAndFacesUp()
        {
            Vector3 center = new(37f, 2f, -21f);
            Vector2[] opening =
            {
                new(-3, -3), new(3, -3), new(3, -1),
                new(-1, -1), new(-1, 3), new(-3, 3)
            };
            for (int i = 0; i < opening.Length; ++i)
                opening[i] += new Vector2(center.x, center.z);
            var floor = BowlFloorMesh.Create(center, 10f, new[] { opening });
            try
            {
                Assert.That(UpwardArea(floor), Is.EqualTo(380f).Within(0.001f));
                Assert.That(Covers(floor, new Vector3(-2f, 0f, 2f)), Is.False);
                Assert.That(Covers(floor, new Vector3(2f, 0f, -2f)), Is.False);
                Assert.That(Covers(floor, new Vector3(2f, 0f, 2f)), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void OverlappingAndNestedOpeningsFormAUnion()
        {
            Vector2[] square = Rectangle(-3f, -3f, 3f, 3f);
            Vector2[] diamond = { new(5f, 0f), new(0f, -5f), new(-5f, 0f), new(0f, 5f) };
            Vector2[] nested = Rectangle(-2f, -2f, 2f, 2f);
            Vector2[] disjoint = Rectangle(6f, 0f, 8f, 2f);
            var floor = BowlFloorMesh.Create(Vector3.zero, 10f, new[] { square, diamond, nested, disjoint });
            try
            {
                Assert.That(UpwardArea(floor), Is.EqualTo(344f).Within(0.001f));
                Assert.That(Covers(floor, new Vector3(4f, 0f, 0f)), Is.False);
                Assert.That(Covers(floor, new Vector3(2.9f, 0f, 2.9f)), Is.False);
                Assert.That(Covers(floor, Vector3.zero), Is.False);
                Assert.That(Covers(floor, new Vector3(7f, 0f, 1f)), Is.False);
                Assert.That(Covers(floor, new Vector3(3.2f, 0f, 2.8f)), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void OpeningCanCrossTheFloorBoundary()
        {
            Vector2[] triangle = { new(0, 2), new(7, 2), new(7, 9) };
            var floor = BowlFloorMesh.Create(Vector3.zero, 4f, new[] { triangle });
            try
            {
                Assert.That(UpwardArea(floor), Is.EqualTo(58f).Within(0.001f));
                Assert.That(Covers(floor, new Vector3(3f, 0f, 3.5f)), Is.False);
                Assert.That(Covers(floor, new Vector3(0.5f, 0f, 3.5f)), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(floor);
            }
        }

        private static Vector2[] Rectangle(float left, float bottom, float right, float top) =>
            new[] { new Vector2(left, bottom), new Vector2(right, bottom), new Vector2(right, top), new Vector2(left, top) };

        private static float UpwardArea(Mesh mesh)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            float total = 0f;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]];
                Vector3 b = vertices[triangles[i + 1]];
                Vector3 c = vertices[triangles[i + 2]];
                Assert.That(a.y, Is.Zero);
                Assert.That(b.y, Is.Zero);
                Assert.That(c.y, Is.Zero);
                float area = Vector3.Cross(b - a, c - a).y * 0.5f;
                Assert.That(area, Is.Positive);
                total += area;
            }
            return total;
        }

        private static bool Covers(Mesh mesh, Vector3 point)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]];
                Vector3 b = vertices[triangles[i + 1]];
                Vector3 c = vertices[triangles[i + 2]];
                if (Vector3.Cross(b - a, point - a).y >= 0f &&
                    Vector3.Cross(c - b, point - b).y >= 0f &&
                    Vector3.Cross(a - c, point - c).y >= 0f)
                    return true;
            }
            return false;
        }
    }
}
