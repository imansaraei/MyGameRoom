using System;
using UnityEngine;

namespace CineHDMI.Core
{
    /// <summary>
    /// Reads live Meta Quest 3 battery telemetry via QuestPowerBridge (Android BatteryManager)
    /// and computes real-time wattage, charge/drain delta, and estimated playtime remaining.
    /// Falls back cleanly to SystemInfo in Editor.
    /// </summary>
    public sealed class PowerTelemetryReader : MonoBehaviour
    {
        private const float Quest3CapacityWh = 19.44f; // 5060 mAh @ 3.84 V typical
        private const float PollIntervalSeconds = 1.0f;

        private float _nextPollTime;
        private float _smoothedWatts = -11.5f;
        private float _pendingToggleDeltaWatts;
        private float _lastToggleTime = -999f;

        public int BatteryPercent { get; private set; } = -1;
        public bool IsCharging { get; private set; }
        public bool IsPluggedIn { get; private set; }
        public float VoltageVolts { get; private set; }
        public float CurrentAmps { get; private set; }
        public float NetWatts { get; private set; } // + charging gain, - net drain
        public float TemperatureC { get; private set; }
        public float EstimatedHoursRemaining { get; private set; }
        public string StatusText { get; private set; } = "Sampling...";
        public string LastDeltaFeedback { get; private set; } = string.Empty;
        public int LeftControllerBatteryPct { get; private set; } = -1;
        public int RightControllerBatteryPct { get; private set; } = -1;

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaObject _context;
        private AndroidJavaClass _powerBridge;
#endif

        private void Awake()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    _context = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                }
                _powerBridge = new AndroidJavaClass("com.cinehdmi.uvc.QuestPowerBridge");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PowerTelemetry] Bridge init failed: {ex.Message}");
            }
#endif
            SampleNow();
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextPollTime)
            {
                _nextPollTime = Time.unscaledTime + PollIntervalSeconds;
                SampleNow();
            }

            // Exponentially decay instant UI delta once real hardware reading settles (~4s)
            if (Mathf.Abs(_pendingToggleDeltaWatts) > 0.01f && Time.unscaledTime - _lastToggleTime > 0.5f)
            {
                _pendingToggleDeltaWatts = Mathf.MoveTowards(_pendingToggleDeltaWatts, 0f, Time.unscaledDeltaTime * 0.45f);
            }
        }

        /// <summary>
        /// Immediately reflects the expected wattage change when the user toggles a Tier 1 setting
        /// so the estimated playtime responds instantaneously while BatteryManager catches up.
        /// Positive wattsSaved means less drain (e.g., +0.8 W saved switching 120->90 Hz).
        /// </summary>
        public void NotifyTogglePowerDelta(float wattsSaved, string label)
        {
            _pendingToggleDeltaWatts = Mathf.Clamp(_pendingToggleDeltaWatts + wattsSaved, -5f, 5f);
            _lastToggleTime = Time.unscaledTime;
            string sign = wattsSaved >= 0f ? "saves" : "adds";
            LastDeltaFeedback = $"{label}: {sign} ~{Mathf.Abs(wattsSaved):0.0} W";
            RecomputeEstimate();
        }

        public void SampleNow()
        {
            float rawWatts = _smoothedWatts;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (_powerBridge != null && _context != null)
                {
                    string snap = _powerBridge.CallStatic<string>("getBatterySnapshot", _context);
                    if (!string.IsNullOrEmpty(snap))
                    {
                        string[] parts = snap.Split('|');
                        if (parts.Length >= 8)
                        {
                            int lvl = int.TryParse(parts[0], out var p0) ? p0 : -1;
                            int status = int.TryParse(parts[1], out var p1) ? p1 : 0;
                            int plugged = int.TryParse(parts[2], out var p2) ? p2 : 0;
                            int mv = int.TryParse(parts[3], out var p3) ? p3 : 0;
                            long ua = long.TryParse(parts[4], out var p4) ? p4 : 0;
                            int deciC = int.TryParse(parts[5], out var p5) ? p5 : 0;
                            int bmCap = int.TryParse(parts[7], out var p7) ? p7 : lvl;

                            BatteryPercent = bmCap >= 0 ? bmCap : lvl;
                            IsPluggedIn = plugged != 0;
                            IsCharging = status == 2 || status == 5; // CHARGING or FULL
                            VoltageVolts = mv * 0.001f;
                            float amps = ua * 0.000001f;
                            // Normalize sign: Quest reports negative or positive current depending on firmware
                            CurrentAmps = Mathf.Abs(amps);
                            TemperatureC = deciC * 0.1f;

                            if (VoltageVolts > 2.5f && CurrentAmps > 0.01f)
                            {
                                float magW = VoltageVolts * CurrentAmps;
                                // If plugged and status==CHARGING, net gain is positive; otherwise net drain negative
                                if (IsCharging && status == 2 && ua > 0)
                                    rawWatts = magW;
                                else if (ua < 0)
                                    rawWatts = -magW;
                                else
                                    rawWatts = IsCharging ? magW : -magW;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PowerTelemetry] Sample error: {ex.Message}");
            }
#else
            float sysLevel = SystemInfo.batteryLevel;
            BatteryPercent = sysLevel >= 0f ? Mathf.RoundToInt(sysLevel * 100f) : 78;
            IsCharging = SystemInfo.batteryStatus == BatteryStatus.Charging;
            IsPluggedIn = IsCharging || SystemInfo.batteryStatus == BatteryStatus.Full;
            VoltageVolts = 3.92f;
            rawWatts = IsCharging ? 2.4f : -10.8f;
            TemperatureC = 34.5f;
#endif
            _smoothedWatts = Mathf.Lerp(_smoothedWatts, rawWatts, 0.35f);
            SampleControllers();
            RecomputeEstimate();
        }

        private void SampleControllers()
        {
            try
            {
                byte l = OVRInput.GetControllerBatteryPercentRemaining(OVRInput.Controller.LTouch);
                byte r = OVRInput.GetControllerBatteryPercentRemaining(OVRInput.Controller.RTouch);
                LeftControllerBatteryPct = l <= 100 ? l : -1;
                RightControllerBatteryPct = r <= 100 ? r : -1;
            }
            catch
            {
                LeftControllerBatteryPct = -1;
                RightControllerBatteryPct = -1;
            }
        }

        private void RecomputeEstimate()
        {
            NetWatts = _smoothedWatts + _pendingToggleDeltaWatts;
            float pctFrac = BatteryPercent >= 0 ? Mathf.Clamp01(BatteryPercent * 0.01f) : 0.75f;
            float remainingWh = Quest3CapacityWh * pctFrac;

            if (NetWatts > 0.25f)
            {
                float missingWh = Mathf.Max(0.1f, Quest3CapacityWh - remainingWh);
                EstimatedHoursRemaining = missingWh / NetWatts;
                StatusText = $"Charging +{NetWatts:0.0} W (~{FormatDuration(EstimatedHoursRemaining)} to full)";
            }
            else if (Mathf.Abs(NetWatts) <= 0.25f)
            {
                EstimatedHoursRemaining = 99f;
                StatusText = "Balanced (~0.0 W net)";
            }
            else
            {
                float drainW = Mathf.Max(0.5f, -NetWatts);
                EstimatedHoursRemaining = remainingWh / drainW;
                string plugHint = IsPluggedIn ? " (draining while plugged)" : "";
                StatusText = $"-{drainW:0.0} W{plugHint} · ~{FormatDuration(EstimatedHoursRemaining)} left";
            }
        }

        public static string FormatDuration(float hours)
        {
            if (hours >= 24f) return "24h+";
            int totalMins = Mathf.Max(1, Mathf.RoundToInt(hours * 60f));
            int h = totalMins / 60;
            int m = totalMins % 60;
            return h > 0 ? $"{h}h {m:00}m" : $"{m}m";
        }

        private void OnDestroy()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _powerBridge?.Dispose();
            _powerBridge = null;
            _context?.Dispose();
            _context = null;
#endif
        }
    }
}
