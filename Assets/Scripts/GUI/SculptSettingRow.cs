// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using TMPro;
using UnityEngine;

namespace TiltBrush
{
    internal sealed class SculptSettingRow : MonoBehaviour
    {
        [SerializeField] private TextMeshPro m_Label;
        [SerializeField] private TextMeshPro m_Value;
        [SerializeField] private ActionButton m_Decrease;
        [SerializeField] private ActionButton m_Increase;

        internal void Bind(string label, Func<string> value, Action<int> step)
        {
            gameObject.name = label;
            m_Label.text = label;
            m_Value.text = value();
            m_Decrease.AddClickListener(() => Adjust(-1, value, step));
            m_Increase.AddClickListener(() => Adjust(1, value, step));
        }

        private void Adjust(int direction, Func<string> value, Action<int> step)
        {
            step(direction);
            m_Value.text = value();
        }
    }
}
