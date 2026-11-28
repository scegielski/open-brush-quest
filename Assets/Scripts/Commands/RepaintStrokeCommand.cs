// Copyright 2020 The Tilt Brush Authors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//      http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using StrokeFlags = TiltBrush.SketchMemoryScript.StrokeFlags;

namespace TiltBrush
{
    public class RepaintStrokeCommand : BaseCommand
    {
        private const StrokeFlags kBrushAppearanceFlags = TransitionBrush.SurfaceOptionFlags |
            StrokeFlags.CopingDimensionMask;
        private List<Stroke> m_TargetStrokes;
        private List<Color> m_StartColors;
        private List<Guid> m_StartGuids;
        private List<float> m_StartSizes;
        private List<Color> m_EndColors;
        private List<Guid> m_EndGuids;
        private List<float> m_EndSizes;
        private List<StrokeFlags> m_StartSurfaceOptions;
        private List<StrokeFlags> m_EndSurfaceOptions;
        private List<TransitionFinishSettings> m_StartFinishes;
        private List<TransitionFinishSettings> m_EndFinishes;

        public RepaintStrokeCommand(
            Stroke stroke, Color newcolor, Guid newGuid, float newSize, BaseCommand parent = null)
            : this(new List<Stroke> { stroke }, new List<Color> { newcolor }, new List<Guid> { newGuid },
                new List<float> { newSize }, parent) { }

        public RepaintStrokeCommand(List<Stroke> strokes, List<Color> newcolors, List<Guid> newGuids, List<float> newSizes, BaseCommand parent = null) : base(parent)
        {
            m_TargetStrokes = strokes;

            m_StartColors = strokes.Select(s => s.m_Color).ToList();
            m_StartGuids = strokes.Select(s => s.m_BrushGuid).ToList();
            m_StartSizes = strokes.Select(s => s.m_BrushSize).ToList();
            m_StartSurfaceOptions = strokes.Select(s => s.m_Flags & kBrushAppearanceFlags).ToList();
            m_StartFinishes = strokes.Select(s => s.m_TransitionFinish).ToList();

            m_EndColors = newcolors.ToList();
            m_EndGuids = newGuids.ToList();
            m_EndSizes = newSizes.ToList();
            int steelDiameter = TransitionBrush.SteelDiameterHalfInches;
            m_EndSurfaceOptions = new List<StrokeFlags>(strokes.Count);
            m_EndFinishes = new List<TransitionFinishSettings>(strokes.Count);
            for (int i = 0; i < strokes.Count; i++)
            {
                StrokeFlags options = StrokeFlags.None;
                TransitionFinishSettings finish = m_StartFinishes[i];
                if (m_EndGuids[i] == m_StartGuids[i])
                {
                    options = m_StartSurfaceOptions[i];
                }
                else
                {
                    var brush = BrushCatalog.m_Instance.GetBrush(m_EndGuids[i]);
                    if (!TransitionBrush.IsTransition(brush))
                    {
                        // Standalone parts retain only the finish data for their own surface.
                        // Pool coping strokes use size/flags for geometry; the finish remains
                        // available when repainting them back to a transition.
                        var style = TransitionBrush.StyleFor(brush);
                        if (style != TransitionBrush.SweepStyle.PoolCoping)
                        {
                            finish.PoolRadiusHalfInches = 0;
                            finish.PoolDepthHalfInches = 0;
                        }
                        if (style != TransitionBrush.SweepStyle.PoolTile)
                        {
                            finish.TileRepeatPercent = 0;
                            finish.TileColor = default;
                        }
                    }
                    if (TransitionBrush.HasSteelCoping(brush))
                        options = TransitionBrush.FlagsWithSteelDiameter(options, steelDiameter);
                    else if (TransitionBrush.IsStandalonePoolCoping(brush))
                    {
                        options = TransitionBrush.FlagsWithPoolCopingDimensions(options,
                            TransitionBrush.PoolCopingDepthHalfInches);
                        m_EndSizes[i] = TransitionBrush.PoolCopingRadiusInches * TransitionBrush.UnitsPerInch /
                            strokes[i].m_BrushScale;
                    }
                }
                m_EndSurfaceOptions.Add(options);
                m_EndFinishes.Add(finish);
            }
        }

        public override bool NeedsSave { get { return true; } }

        private void ApplyColorAndBrushToObject(Stroke stroke, Color color, Guid brushGuid, float brushSize,
            StrokeFlags surfaceOptions, TransitionFinishSettings finish)
        {
            stroke.m_Color = ColorPickerUtils.ClampLuminance(
                color, BrushCatalog.m_Instance.GetBrush(brushGuid).m_ColorLuminanceMin);
            stroke.m_BrushGuid = brushGuid;
            stroke.m_BrushSize = brushSize;
            stroke.m_Flags = (stroke.m_Flags & ~kBrushAppearanceFlags) | surfaceOptions;
            stroke.m_TransitionFinish = finish;
            stroke.InvalidateCopy();
            stroke.Uncreate();
            stroke.Recreate();
        }

        protected override void OnRedo()
        {
            for (var i = 0; i < m_TargetStrokes.Count; i++)
            {
                ApplyColorAndBrushToObject(m_TargetStrokes[i], m_EndColors[i], m_EndGuids[i], m_EndSizes[i],
                    m_EndSurfaceOptions[i], m_EndFinishes[i]);
            }
        }

        protected override void OnUndo()
        {
            for (var i = 0; i < m_TargetStrokes.Count; i++)
            {
                ApplyColorAndBrushToObject(m_TargetStrokes[i], m_StartColors[i], m_StartGuids[i], m_StartSizes[i],
                    m_StartSurfaceOptions[i], m_StartFinishes[i]);
            }
        }
    }
} // namespace TiltBrush
