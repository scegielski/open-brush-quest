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

        private Func<string> m_ReadValue;

        internal void Bind(string label, Func<string> value, Action<int> step)
        {
            gameObject.name = label;
            m_Label.text = label;
            m_ReadValue = value;
            RefreshValue();
            m_Decrease.AddClickListener(() => Adjust(-1, step));
            m_Increase.AddClickListener(() => Adjust(1, step));
        }

        internal void RefreshValue() => m_Value.text = m_ReadValue();

        private void Adjust(int direction, Action<int> step)
        {
            step(direction);
            RefreshValue();
        }
    }
}
