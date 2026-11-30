// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using TMPro;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace TiltBrush
{
    public sealed class CarouselFrameTiming : MonoBehaviour
    {
        private const float kRefreshSeconds = 0.5f;
        private const string kUnavailable = "Frame timing unavailable";

        [SerializeField] private TextMeshPro m_Readout;

        private float m_NextSampleTime;
        private (int? Cpu, int? Gpu, int? Headroom, int? Fps) m_Displayed;
        private bool m_LoggedTiming;
        private bool m_ShowFps;

        internal static void AttachToSkaterHud(TextMeshPro label)
        {
            label.gameObject.SetActive(false);
            var timing = label.gameObject.AddComponent<CarouselFrameTiming>();
            timing.m_Readout = label;
            timing.m_ShowFps = true;
            label.gameObject.SetActive(true);
        }

        private void Start()
        {
            if (!m_ShowFps && (!App.Config.IsMobileHardware || App.Config.m_SdkMode != SdkMode.UnityXR))
                gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            m_Readout.SetText(kUnavailable);
            m_Displayed = default;
            m_NextSampleTime = 0f;
        }

        private void Update()
        {
            if (Time.unscaledTime < m_NextSampleTime)
                return;
            m_NextSampleTime = Time.unscaledTime + kRefreshSeconds;
            int? fps = m_ShowFps ? QualityControls.m_Instance?.FramesInLastSecond : null;
            if (fps == 0)
                fps = null;

            var display = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XRDisplaySubsystem>();
            if (display == null || !display.running)
            {
                UpdateReadout(float.NaN, float.NaN, float.NaN, fps);
                return;
            }

            // OpenXR's raw Meta CPU counter is in milliseconds. Unity's GPU accessor returns seconds.
            float cpuMs = UnityEngine.XR.Provider.XRStats.TryGetStat(display, "perfmetrics.appcputime", out float cpu)
                ? cpu : float.NaN;
            float gpuMs = display.TryGetAppGPUTimeLastFrame(out float gpu) ? gpu * 1000f : float.NaN;
            float refreshHz = display.TryGetDisplayRefreshRate(out float hz) ? hz : float.NaN;
            UpdateReadout(cpuMs, gpuMs, refreshHz, fps);
            if (Debug.isDebugBuild && !m_ShowFps && !m_LoggedTiming && m_Displayed.Headroom.HasValue)
            {
                Debug.Log($"Carousel frame timing: {m_Readout.text.Replace('\n', ',')}");
                m_LoggedTiming = true;
            }
        }

        internal void UpdateReadout(float cpuMs, float gpuMs, float refreshHz, int? fps = null)
        {
            int? cpu = TimingInTenths(cpuMs);
            int? gpu = TimingInTenths(gpuMs);
            int? headroom = null;
            if ((cpu.HasValue || gpu.HasValue) && float.IsFinite(refreshHz) && refreshHz > 0f)
            {
                // CPU and GPU are pipelined. The slower stage gives an estimate of app headroom.
                float slowerMs = Mathf.Max(cpu.HasValue ? cpuMs : 0f, gpu.HasValue ? gpuMs : 0f);
                headroom = Mathf.RoundToInt((1000f / refreshHz - slowerMs) * 10f);
            }

            var sample = (cpu, gpu, headroom, fps);
            if (sample == m_Displayed)
                return;
            m_Displayed = sample;

            string format = (cpu.HasValue, gpu.HasValue, headroom.HasValue) switch
            {
                (true, true, true) => "CPU {0:1} ms   GPU {1:1} ms\nApp headroom ~{2:1} ms",
                (true, false, true) => "CPU {0:1} ms\nCPU margin ~{2:1} ms",
                (false, true, true) => "GPU {1:1} ms\nGPU margin ~{2:1} ms",
                (true, true, false) => "CPU {0:1} ms   GPU {1:1} ms\nHeadroom unavailable",
                (true, false, false) => "CPU {0:1} ms\nHeadroom unavailable",
                (false, true, false) => "GPU {1:1} ms\nHeadroom unavailable",
                _ => kUnavailable
            };
            if (fps.HasValue)
                format = "{3:0} FPS\n" + format;
            m_Readout.SetText(format, cpu.GetValueOrDefault() * 0.1f, gpu.GetValueOrDefault() * 0.1f,
                headroom.GetValueOrDefault() * 0.1f, fps.GetValueOrDefault());
        }

        private static int? TimingInTenths(float ms) =>
            float.IsFinite(ms) && ms > 0f ? Mathf.RoundToInt(ms * 10f) : null;
    }
}
