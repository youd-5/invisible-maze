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
    /// ・鬼（ホスト）は、最初に届いたパケットの送り主を相手として覚える
    /// ・逃げる役は鬼のIPアドレスを指定して送る
    /// 毎回「今の状態を丸ごと」送るので、パケットが途中で消えても次で追いつく。
    /// ブロードキャストを使わないので、iPhoneでも特別な権限なしで動く（初回に「ローカルネットワーク」の許可が出る）。
    /// </summary>
    public class MazeNet : IDisposable
    {
        public const int Port = 47777;

        UdpClient udp;
        IPEndPoint peer;
        readonly bool learnPeer;

        public float LastReceiveTime { get; private set; } = -999f;
        public bool Connected => Time.realtimeSinceStartup - LastReceiveTime < 3f;
        public string PeerAddress => peer?.Address.ToString();
        public string Error { get; private set; }

        // 診断用
        public int SentCount { get; private set; }
        public int SendFailCount { get; private set; }
        public int ReceivedCount { get; private set; }
        public string LastSendError { get; private set; }

        public MazeNet(bool isHost)
        {
            learnPeer = isHost;
            Open();
        }

        /// <summary>
        /// ソケットを開く。役を選び直したり、アプリが裏から戻ったりしたときに同じポートを
        /// すぐ使い直せるよう、ReuseAddress を付けてから bind する。
        /// </summary>
        void Open()
        {
            Error = null;
            try
            {
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
                udp.Client.Blocking = false;
            }
            catch (Exception e)
            {
                Error = "通信の準備に失敗しました: " + e.Message;
                udp = null;
            }
        }

        /// <summary>アプリが裏から戻ったときなど、ソケットを作り直す（相手の指定は残す）</summary>
        public void Reopen()
        {
            try { udp?.Close(); } catch (Exception) { }
            udp = null;
            Open();
        }

        /// <summary>入力されたIPアドレスを整える（全角数字・全角ピリオド・「。」・空白に対応）</summary>
        public static string NormalizeIp(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c >= '０' && c <= '９') sb.Append((char)('0' + (c - '０')));
                else if (c == '．' || c == '。' || c == '、' || c == ',') sb.Append('.');
                else if (char.IsWhiteSpace(c) || c == '　') continue;
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public bool SetPeer(string ip)
        {
            if (!IPAddress.TryParse(NormalizeIp(ip), out var addr) || addr.AddressFamily != AddressFamily.InterNetwork) return false;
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
            if (peer == null) return;
            SendTo(peer, msg);
        }

        /// <summary>指定した相手に送る（部屋を作った鬼が、参加者それぞれに送るときに使う）</summary>
        public void SendTo(IPEndPoint to, string msg)
        {
            if (udp == null) return;
            var bytes = Encoding.UTF8.GetBytes(msg);
            try { udp.Send(bytes, bytes.Length, to); SentCount++; }
            catch (Exception e)
            {
                // iPhoneでローカルネットワークの許可前などは失敗するが、次回また送る
                SendFailCount++;
                LastSendError = e.Message;
            }
        }

        /// <summary>
        /// iPhoneの「ローカルネットワーク」許可画面を出すために、同じネットワーク内（ルーター）へ小さなデータを送る。
        /// iPhoneはアプリが自分から送ったときに初めて許可を求めるので、待つだけの鬼にもこれが必要。
        /// </summary>
        public void PokeLocalNetwork(string localIp)
        {
            if (!IPAddress.TryParse(localIp, out var addr)) return;
            var b = addr.GetAddressBytes();
            b[3] = 1; // 多くのWi-Fiやテザリングでは .1 がルーター（つながらなくても許可画面は出る）
            SendTo(new IPEndPoint(new IPAddress(b), Port), "IM3|hello");
        }

        /// <summary>届いているパケットを全部取り出す（毎フレーム呼ぶ）</summary>
        public List<string> Receive() => ReceiveWithSender().ConvertAll(x => x.text);

        /// <summary>届いているパケットを、送り主と一緒に全部取り出す（部屋を作った鬼が、誰からのデータか見分けるために使う）</summary>
        public List<(IPEndPoint from, string text)> ReceiveWithSender()
        {
            var list = new List<(IPEndPoint, string)>();
            if (udp == null) return list;
            try
            {
                while (udp.Available > 0)
                {
                    IPEndPoint from = null;
                    var bytes = udp.Receive(ref from);
                    var text = Encoding.UTF8.GetString(bytes);
                    if (!text.StartsWith("IM3|")) continue; // 「IM3|hello」もここで受け取り、ゲーム側で無視する
                    if (text == "IM3|hello") continue;
                    if (learnPeer) peer = from;
                    LastReceiveTime = Time.realtimeSinceStartup;
                    ReceivedCount++;
                    list.Add((from, text));
                }
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>このスマホのIPアドレスの候補（Wi-Fiらしいものを先頭に）。鬼の画面に表示する</summary>
        public static List<string> LocalIPv4Candidates()
        {
            var found = new List<(string ip, int score)>();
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
                        // iPhone: en0=Wi-Fi, bridge100=テザリング元 / Android: wlan0, ap0, swlan0
                        if (ni.Name.StartsWith("en") || ni.Name.StartsWith("wlan") || ni.Name.StartsWith("ap") ||
                            ni.Name.StartsWith("swlan") || ni.Name.StartsWith("bridge")) score += 2;
                        if (ni.Name.StartsWith("pdp_ip") || ni.Name.StartsWith("rmnet") || ni.Name.StartsWith("ccmni")) score -= 3; // モバイル回線
                        if (s.StartsWith("192.168.") || s.StartsWith("172.20.10.")) score += 1;
                        if (found.Exists(f => f.ip == s)) continue;
                        found.Add((s, score));
                    }
                }
            }
            catch (Exception) { }
            found.Sort((a, b) => b.score.CompareTo(a.score));
            return found.ConvertAll(f => f.ip);
        }

        /// <summary>いちばんWi-Fiらしいアドレス</summary>
        public static string LocalIPv4()
        {
            var list = LocalIPv4Candidates();
            return list.Count > 0 ? list[0] : "（取得できません）";
        }

        public void Dispose()
        {
            try { udp?.Close(); } catch (Exception) { }
            udp = null;
        }
    }
}
