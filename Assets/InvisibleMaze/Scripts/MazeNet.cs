using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

namespace InvisibleMaze
{
    /// <summary>
    /// 同じWi-Fi内の2台をUDPでつなぐ、ごく簡単な通信。
    /// ・鬼（ホスト）は待つだけ。最初に届いたパケットの送り主を相手として覚える
    /// ・逃げる役は鬼のIPアドレスを指定して送る
    /// 毎回「今の状態を丸ごと」送るので、パケットが途中で消えても次で追いつく。
    /// ブロードキャストを使わないので、iPhoneでも特別な権限なしで動く（初回に「ローカルネットワーク」の許可が出る）。
    /// </summary>
    public class MazeNet : IDisposable
    {
        public const int Port = 47777;

        readonly UdpClient udp;
        IPEndPoint peer;
        readonly bool learnPeer;

        public float LastReceiveTime { get; private set; } = -999f;
        public bool Connected => Time.realtimeSinceStartup - LastReceiveTime < 3f;
        public string PeerAddress => peer?.Address.ToString();
        public string Error { get; private set; }

        public MazeNet(bool isHost)
        {
            learnPeer = isHost;
            try
            {
                udp = new UdpClient(Port);
                udp.Client.Blocking = false;
            }
            catch (Exception e)
            {
                Error = "通信の準備に失敗しました: " + e.Message;
            }
        }

        public bool SetPeer(string ip)
        {
            if (!IPAddress.TryParse(ip.Trim(), out var addr)) return false;
            peer = new IPEndPoint(addr, Port);
            return true;
        }

        /// <summary>相手の指定を消す（逃げる役がIPアドレスを入力し直すとき）</summary>
        public void ClearPeer()
        {
            peer = null;
            LastReceiveTime = -999f;
        }

        public void Send(string msg)
        {
            if (udp == null || peer == null) return;
            var bytes = Encoding.UTF8.GetBytes(msg);
            try { udp.Send(bytes, bytes.Length, peer); }
            catch (Exception) { /* iPhoneでローカルネットワークの許可前などは失敗するが、次回また送る */ }
        }

        /// <summary>届いているパケットを全部取り出す（毎フレーム呼ぶ）</summary>
        public List<string> Receive()
        {
            var list = new List<string>();
            if (udp == null) return list;
            try
            {
                while (udp.Available > 0)
                {
                    IPEndPoint from = null;
                    var bytes = udp.Receive(ref from);
                    if (learnPeer) peer = from;
                    LastReceiveTime = Time.realtimeSinceStartup;
                    list.Add(Encoding.UTF8.GetString(bytes));
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>このスマホのWi-FiのIPアドレス（鬼の画面に表示する用）</summary>
        public static string LocalIPv4()
        {
            // モバイル回線より Wi-Fi（iPhone: en0 / Android: wlan0、または家庭用のアドレス帯）を優先する
            string best = null;
            int bestScore = -1;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up &&
                        ni.OperationalStatus != OperationalStatus.Unknown) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var s = ua.Address.ToString();
                        if (s.StartsWith("127.") || s.StartsWith("169.254.")) continue;
                        int score = 0;
                        if (ni.Name.StartsWith("en") || ni.Name.StartsWith("wlan") || ni.Name.StartsWith("ap")) score += 2;
                        if (s.StartsWith("192.168.") || s.StartsWith("10.") || s.StartsWith("172.")) score += 1;
                        if (score > bestScore) { bestScore = score; best = s; }
                    }
                }
            }
            catch (Exception) { }
            return best ?? "（取得できません）";
        }

        public void Dispose()
        {
            udp?.Close();
        }
    }
}
