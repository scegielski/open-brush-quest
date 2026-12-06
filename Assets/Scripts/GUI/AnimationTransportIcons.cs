// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace TiltBrush
{
    internal sealed class AnimationTransportIcons : MonoBehaviour
    {
        internal enum Glyph { Previous, Play, Next, Loop, Add, Delete, Earlier, Later, Copy, Paste, Select, Move, Rotate, Pause }

        private readonly Mesh[] m_Meshes = new Mesh[(int)Glyph.Pause + 1];
        private (TextActionButton Button, MeshFilter Shape, MeshRenderer Renderer)[] m_Buttons;
        private Material m_Ready;
        private Material m_Disabled;

        internal void Initialize(params TextActionButton[] buttons)
        {
            var shader = Resources.Load<Shader>("Brushes/Basic/Transition/TransitionPreviewLine");
            m_Ready = new Material(shader) { color = new Color(0.91f, 0.96f, 1f) };
            m_Ready.SetFloat("_Dashed", 0f);
            m_Disabled = new Material(m_Ready) { color = new Color(0.38f, 0.43f, 0.49f) };
            for (int i = 0; i < m_Meshes.Length; i++)
                m_Meshes[i] = MakeGlyph((Glyph)i);

            m_Buttons = new (TextActionButton, MeshFilter, MeshRenderer)[buttons.Length];
            for (int i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                button.GetComponentInChildren<TextMeshPro>(true).enabled = false;
                var icon = new GameObject("Transport icon") { layer = button.gameObject.layer };
                icon.transform.SetParent(button.transform, false);
                var scale = button.transform.localScale;
                icon.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f);
                icon.transform.localPosition = Vector3.back * 0.03f;
                var shape = icon.AddComponent<MeshFilter>();
                shape.sharedMesh = m_Meshes[i];
                var renderer = icon.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = m_Ready;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                m_Buttons[i] = (button, shape, renderer);
            }
        }

        internal void Refresh(bool playing)
        {
            m_Buttons[(int)Glyph.Play].Shape.sharedMesh = m_Meshes[(int)(playing ? Glyph.Pause : Glyph.Play)];
            foreach (var (button, _, renderer) in m_Buttons)
            {
                var material = button.IsAvailable() ? m_Ready : m_Disabled;
                if (renderer.sharedMaterial != material)
                    renderer.sharedMaterial = material;
            }
        }

        private static Mesh MakeGlyph(Glyph glyph)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            void Triangle(Vector2 a, Vector2 b, Vector2 c)
            {
                int index = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                triangles.Add(index);
                triangles.Add(index + 1);
                triangles.Add(index + 2);
            }

            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
            {
                Triangle(a, b, c);
                Triangle(a, c, d);
            }

            void Bar(float x, float y, float width, float height)
            {
                var half = new Vector2(width, height) * 0.5f;
                var center = new Vector2(x, y);
                Quad(center - half, center + new Vector2(half.x, -half.y), center + half,
                    center + new Vector2(-half.x, half.y));
            }

            void Line(Vector2 from, Vector2 to, float width)
            {
                var direction = (to - from).normalized;
                var edge = new Vector2(-direction.y, direction.x) * (width * 0.5f);
                Quad(from - edge, to - edge, to + edge, from + edge);
            }

            void Ring(Vector2 center, float x, float y, float angle, float width)
            {
                const int segments = 24;
                float cosine = Mathf.Cos(angle);
                float sine = Mathf.Sin(angle);
                Vector2 Point(int index)
                {
                    float phase = index * (2f * Mathf.PI / segments);
                    float horizontal = Mathf.Cos(phase) * x;
                    float vertical = Mathf.Sin(phase) * y;
                    return center + new Vector2(cosine * horizontal - sine * vertical, sine * horizontal + cosine * vertical);
                }

                for (int i = 0; i < segments; i++)
                    Line(Point(i), Point(i + 1), width);
            }

            void KeyMark(float x, float y, float scale)
            {
                Ring(new(x - 0.036f * scale, y), 0.030f * scale, 0.030f * scale, 0f, 0.021f * scale);
                Bar(x + 0.026f * scale, y, 0.070f * scale, 0.021f * scale);
                Bar(x + 0.029f * scale, y - 0.012f * scale, 0.016f * scale, 0.025f * scale);
                Bar(x + 0.053f * scale, y - 0.012f * scale, 0.016f * scale, 0.025f * scale);
            }

            float direction = glyph is Glyph.Previous or Glyph.Earlier ? -1f : 1f;
            switch (glyph)
            {
                case Glyph.Play:
                    Triangle(new(-0.063f, -0.083f), new(-0.063f, 0.083f), new(0.093f, 0f));
                    break;
                case Glyph.Pause:
                    Bar(-0.043f, 0f, 0.044f, 0.163f);
                    Bar(0.043f, 0f, 0.044f, 0.163f);
                    break;
                case Glyph.Previous:
                case Glyph.Next:
                    Triangle(new(-0.092f * direction, -0.075f), new(-0.092f * direction, 0.075f), new(0.059f * direction, 0f));
                    Bar(0.083f * direction, 0f, 0.03f, 0.15f);
                    break;
                case Glyph.Loop:
                    Bar(0f, 0.055f, 0.14f, 0.021f);
                    Bar(0f, -0.055f, 0.14f, 0.021f);
                    Bar(-0.079f, 0.02f, 0.021f, 0.089f);
                    Bar(0.079f, -0.02f, 0.021f, 0.089f);
                    Triangle(new(0.057f, 0.017f), new(0.057f, 0.093f), new(0.108f, 0.055f));
                    Triangle(new(-0.057f, -0.017f), new(-0.057f, -0.093f), new(-0.108f, -0.055f));
                    break;
                case Glyph.Copy:
                    Bar(-0.079f, 0.028f, 0.022f, 0.119f);
                    Bar(-0.029f, 0.082f, 0.122f, 0.022f);
                    goto case Glyph.Paste;
                case Glyph.Paste:
                    Bar(-0.043f, -0.019f, 0.022f, 0.129f);
                    Bar(0.079f, -0.019f, 0.022f, 0.129f);
                    Bar(0.018f, 0.046f, 0.122f, 0.022f);
                    Bar(0.018f, -0.084f, 0.122f, 0.022f);
                    if (glyph == Glyph.Paste)
                    {
                        Bar(-0.017f, 0.073f, 0.079f, 0.025f);
                    }
                    KeyMark(0.019f, -0.014f, 0.68f);
                    break;
                case Glyph.Add:
                case Glyph.Delete:
                    KeyMark(-0.035f, 0.007f, 1f);
                    Bar(0.079f, 0f, 0.067f, 0.023f);
                    if (glyph == Glyph.Add)
                        Bar(0.079f, 0f, 0.023f, 0.067f);
                    break;
                case Glyph.Select:
                    Triangle(new(-0.068f, 0.096f), new(-0.052f, -0.069f), new(0.082f, 0.001f));
                    Line(new(-0.019f, 0.007f), new(0.039f, -0.087f), 0.032f);
                    break;
                case Glyph.Move:
                    Bar(0f, 0f, 0.159f, 0.021f);
                    Bar(0f, 0f, 0.021f, 0.153f);
                    Triangle(new(0f, 0.106f), new(-0.034f, 0.062f), new(0.034f, 0.062f));
                    Triangle(new(0f, -0.106f), new(0.034f, -0.062f), new(-0.034f, -0.062f));
                    Triangle(new(-0.106f, 0f), new(-0.062f, -0.034f), new(-0.062f, 0.034f));
                    Triangle(new(0.106f, 0f), new(0.062f, 0.034f), new(0.062f, -0.034f));
                    break;
                case Glyph.Rotate:
                    Ring(Vector2.zero, 0.093f, 0.093f, 0f, 0.015f);
                    Ring(Vector2.zero, 0.093f, 0.037f, 0.65f, 0.015f);
                    Ring(Vector2.zero, 0.093f, 0.037f, -0.65f, 0.015f);
                    break;
                default:
                    Quad(new(-0.073f * direction, 0.085f), new(-0.033f * direction, 0.085f),
                        new(0.074f * direction, 0f), new(0.035f * direction, 0f));
                    Quad(new(-0.073f * direction, -0.085f), new(-0.033f * direction, -0.085f),
                        new(0.074f * direction, 0f), new(0.035f * direction, 0f));
                    break;
            }
            var mesh = new Mesh { name = "Animation " + glyph };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        private void OnDestroy()
        {
            foreach (var mesh in m_Meshes)
                UnityEngine.Object.Destroy(mesh);
            UnityEngine.Object.Destroy(m_Ready);
            UnityEngine.Object.Destroy(m_Disabled);
        }
    }
}
