using System;
using System.Collections;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SaltLine
{
    [Serializable]
    public sealed class RoomOverlay
    {
        public string network, secret, address, hostAddress, peer;
    }

    internal sealed class IntegratedRoomNetwork : IDisposable
    {
        public bool Ready { get; private set; }
        public string Failure { get; private set; } = "";
        bool requested;
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaClass bridge;
        AndroidJavaObject activity;
#endif

        internal static bool Valid(RoomOverlay config)
        {
            if (config == null || config.network == null || config.secret == null ||
                !Regex.IsMatch(config.network, "\\Asaltline-[0-9a-f]{32}\\z") ||
                !Regex.IsMatch(config.secret, "\\A[0-9a-f]{64}\\z") ||
                config.hostAddress != "10.203.77.1" ||
                config.peer != "udp://156.254.6.107:11010" || config.address == null)
                return false;
            string prefix = "10.203.77.";
            return config.address.StartsWith(prefix, StringComparison.Ordinal) &&
                byte.TryParse(config.address.Substring(prefix.Length), out byte last) &&
                last >= 1 && last <= 254 && config.address == prefix + last;
        }

        internal static string Configuration(RoomOverlay config)
        {
            if (!Valid(config)) throw new ArgumentException("Invalid room network configuration");
            return "instance_name = \"saltline-room\"\n" +
                "ipv4 = \"" + config.address + "/24\"\n" +
                "hostname = \"saltline-player\"\n" +
                "listeners = [\"udp://0.0.0.0:0\", \"tcp://0.0.0.0:0\"]\n" +
                "stun_servers = [\"156.254.6.107:3478\", \"156.254.6.107:3479\"]\n" +
                "tcp_stun_servers = [\"156.254.6.107:3478\"]\nstun_servers_v6 = []\n" +
                "[network_identity]\nnetwork_name = \"" + config.network +
                "\"\nnetwork_secret = \"" + config.secret + "\"\n" +
                "[[peer]]\nuri = \"" + config.peer + "\"\n" +
                "[[peer]]\nuri = \"tcp://156.254.6.107:11010\"\n" +
                "[flags]\nenable_encryption = true\nenable_ipv6 = true\n" +
                "bind_device = false\nmtu = 1380\nrelay_network_whitelist = \"\"\n" +
                "disable_relay_data = true\n";
        }

        public IEnumerator Start(RoomOverlay config, float until, Action<string> progress = null)
        {
            Dispose();
            Failure = "";
            if (!Valid(config))
            {
                Failure = "大厅需要升级自动组网服务";
                yield break;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Begin(config)) yield break;
            string lastState = "";
            var pollInterval = new WaitForSecondsRealtime(.1f);
            while (Time.realtimeSinceStartup < until)
            {
                string state = State();
                if (state != lastState)
                {
                    lastState = state;
                    if (state == "permission" || state == "connecting") progress?.Invoke(state);
                }
                if (state == "ready") { Ready = true; yield break; }
                if (state == "failed" || state == "idle") break;
                yield return pollInterval;
            }
            if (Failure.Length == 0) Failure = "自动组网未完成，请确认联机连接授权后重试";
            Dispose();
#else
            Failure = "此自动组网版本需要在安卓设备中运行";
            yield break;
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        bool Begin(RoomOverlay config)
        {
            try
            {
                bridge = new AndroidJavaClass("com.saltline.network.RoomNetwork");
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                    activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
                requested = true;
                bridge.CallStatic("start", activity, Configuration(config), config.address);
                return true;
            }
            catch (AndroidJavaException)
            {
                Failure = "无法启动内置联机模块，请更新游戏";
                Dispose();
                return false;
            }
        }

        string State()
        {
            try
            {
                string state = bridge.CallStatic<string>("getState");
                if (state == "failed") Failure = bridge.CallStatic<string>("getError");
                return state;
            }
            catch (AndroidJavaException)
            {
                Failure = "内置联机连接已中断";
                return "failed";
            }
        }
#endif

        public void Dispose()
        {
            Ready = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            try { if (requested && bridge != null && activity != null) bridge.CallStatic("stop", activity); }
            catch (AndroidJavaException) {}
            bridge?.Dispose();
            activity?.Dispose();
            bridge = null;
            activity = null;
#endif
            requested = false;
        }
    }
}
