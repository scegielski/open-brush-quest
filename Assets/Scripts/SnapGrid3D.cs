// MIT License
//
// Copyright (c) 2020 fuqunaga
// https://github.com/fuqunaga/Grid3D
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using TiltBrush;
using UnityEngine;

[ExecuteInEditMode]
public class SnapGrid3D : MonoBehaviour
{
    public static class ShaderParam
    {
        public static readonly int Color = Shader.PropertyToID("_Color");
        public static readonly int Pointer = Shader.PropertyToID("_Pointer_GS");
        public static readonly int CanvasOrigin = Shader.PropertyToID("_CanvasOrigin_GS");
        public static readonly int GridCount = Shader.PropertyToID("_GridCount");
        public static readonly int GridInterval = Shader.PropertyToID("_GridInterval");
        public static readonly int LineWidth = Shader.PropertyToID("_LineWidth");
        public static readonly int LineLength = Shader.PropertyToID("_LineLength");
        public static readonly int CanvasToWorldMatrix = Shader.PropertyToID("_CanvasToWorldMatrix");
        public static readonly int WorldToCanvasMatrix = Shader.PropertyToID("_WorldToCanvasMatrix");
        public static readonly int CanvasScale = Shader.PropertyToID("_CanvasScale");
    }

    private static readonly int kFloorGrid = Shader.PropertyToID("_FloorGrid");
    private static readonly int kFloorHeight = Shader.PropertyToID("_FloorHeight");
    private const float kFloorViewRadius = 4.5f * App.METERS_TO_UNITS;
    private const float kFloorLineWidth = 0.004f * App.METERS_TO_UNITS;
    private const int kBothFloorAxes = 3;

    public Material material;
    public Color color;
    public Vector3Int gridCount = Vector3Int.one * 5;
    public float gridInterval = 2f;
    public float lineLength = 0.3f;
    public float lineWidth = 0.01f;

    private Transform toolTransform;
    private Transform canvasTransform;
    private MaterialPropertyBlock materialProperties;
    private MaterialPropertyBlock floorProperties;
    private MaterialPropertyBlock constructionProperties;

    private void LateUpdate()
    {
        if (!Application.isPlaying || App.Instance == null || !App.Instance.IsInStateThatAllowsPainting())
            return;

        canvasTransform = App.Scene.ActiveCanvas.transform;
        float floorHeight = App.Scene.FloorHeightCanvasUnits;
        float canvasScale = Mathf.Abs(canvasTransform.lossyScale.x);

        if (gridInterval > 0f)
            RenderSnapPoints(canvasScale, floorHeight);
        if (SnapSettingsPanel.ShowGrid)
            RenderFloorGrid(SelectionManager.m_Instance.ConfiguredSnappingGridSize, canvasScale, floorHeight,
                color, ref floorProperties);
        if (PanelManager.m_Instance?.ConstructionPlaneVisible == true ||
            SketchControlsScript.m_Instance?.BuildPlanePlacementActive == true ||
            (SnapSettingsPanel.ShowConstructionPlane && SketchSurfacePanel.m_Instance?.ActiveTool is FreePaintTool))
        {
            float spacing = Mathf.Max(SelectionManager.m_Instance.ConfiguredSnappingGridSize,
                6f * TransitionBrush.UnitsPerInch);
            float buildHeight = floorHeight + App.Scene.DisplayedBuildPlaneOffsetHalfInches * SceneScript.BuildPlaneUnitsPerStep;
            RenderFloorGrid(spacing, canvasScale, buildHeight, new Color(0.2f, 0.8f, 1f, 0.92f),
                ref constructionProperties);
        }
    }

    private void RenderSnapPoints(float canvasScale, float floorHeight)
    {
        var currentTool = SketchSurfacePanel.m_Instance.ActiveTool;
        if (currentTool is StrokeModificationTool)
        {
            toolTransform = (currentTool as StrokeModificationTool).m_ToolTransform;
        }
        else if (currentTool is FreePaintTool)
        {
            toolTransform = PointerManager.m_Instance.MainPointer.transform;
        }
        else
        {
            // Not sure what to fall back to for general cases.
            toolTransform = currentTool.transform;
        }

        materialProperties ??= new MaterialPropertyBlock();
        materialProperties.SetMatrix(ShaderParam.CanvasToWorldMatrix, canvasTransform.localToWorldMatrix);
        materialProperties.SetMatrix(ShaderParam.WorldToCanvasMatrix, canvasTransform.worldToLocalMatrix);
        materialProperties.SetVector(ShaderParam.Pointer, toolTransform.position);
        materialProperties.SetVector(ShaderParam.CanvasOrigin, canvasTransform.position);
        materialProperties.SetColor(ShaderParam.Color, color);
        materialProperties.SetVector(ShaderParam.GridCount, (Vector3)gridCount);
        materialProperties.SetFloat(ShaderParam.GridInterval, gridInterval);
        materialProperties.SetFloat(ShaderParam.LineWidth, lineWidth);
        materialProperties.SetFloat(ShaderParam.LineLength, lineLength);
        materialProperties.SetFloat(kFloorHeight, floorHeight);
        materialProperties.SetFloat(ShaderParam.CanvasScale, canvasScale);

        var lineVertexCount = 6 * 2;
        var starVertexCount = lineVertexCount * 3;
        var vertexCount = gridCount.x * gridCount.y * gridCount.z * starVertexCount;

        // RenderPrimitives submits the grid through the active render pipeline. OnRenderObject and
        // DrawProceduralNow rely on Camera.current, which is not set reliably while URP renders.
        float maxGridCount = Mathf.Max(gridCount.x, Mathf.Max(gridCount.y, gridCount.z));
        float boundsSize = gridInterval * (maxGridCount + lineLength + 2f) * canvasScale;
        var renderParams = new RenderParams(material)
        {
            layer = gameObject.layer,
            matProps = materialProperties,
            worldBounds = new Bounds(toolTransform.position, Vector3.one * boundsSize),
        };
        Graphics.RenderPrimitives(renderParams, MeshTopology.Triangles, vertexCount);
    }

    private void RenderFloorGrid(float spacing, float canvasScale, float floorHeight, Color tint,
        ref MaterialPropertyBlock properties)
    {
        if (spacing <= 0f || canvasScale <= 0f)
            return;

        float halfWidth = kFloorViewRadius / canvasScale;
        Vector3 center = canvasTransform.InverseTransformPoint(ViewpointScript.Head.position);
        center.y = floorHeight;

        properties ??= new MaterialPropertyBlock();
        properties.SetMatrix(ShaderParam.CanvasToWorldMatrix, canvasTransform.localToWorldMatrix);
        properties.SetFloat(ShaderParam.GridInterval, spacing);
        properties.SetFloat(kFloorHeight, floorHeight);
        properties.SetFloat(ShaderParam.LineWidth, Mathf.Min(kFloorLineWidth / canvasScale, spacing * 0.12f));
        float alpha = tint.a * 0.54f;
        properties.SetColor(ShaderParam.Color, new Color(tint.r * alpha, tint.g * alpha, tint.b * alpha, alpha));
        properties.SetVector(kFloorGrid, new Vector4(center.x, center.z, halfWidth, kBothFloorAxes));

        float boundsWidth = kFloorViewRadius * (2f * Mathf.Sqrt(2f));
        var renderParams = new RenderParams(material)
        {
            layer = gameObject.layer,
            matProps = properties,
            worldBounds = new Bounds(canvasTransform.TransformPoint(center), Vector3.one * boundsWidth),
        };
        Graphics.RenderPrimitives(renderParams, MeshTopology.Triangles, 6);
    }
}
