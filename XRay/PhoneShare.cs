using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElhattabXRay
{
    /// <summary>"To phone": shows a QR code; the phone (on the clinic's Wi-Fi) opens the X-ray from this PC and can save it.
    /// A tiny web server runs only while the window is open, with a random address that changes every time.</summary>
    public static class PhoneShare
    {
        public static void Show(IWin32Window owner, Bitmap picture, string name)
        {
            byte[] jpg;
            using (var ms = new MemoryStream())
            {
                var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                var ps = new EncoderParameters(1); ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                picture.Save(ms, enc, ps); jpg = ms.ToArray();
            }
            string ip = LocalIp();
            if (ip == null) { MessageBox.Show(owner, "This PC isn't on a network, so the phone can't reach it. Connect the PC to the clinic's Wi-Fi or router.", "To phone"); return; }
            string token = Guid.NewGuid().ToString("N").Substring(0, 12);
            var listener = new TcpListener(IPAddress.Any, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string url = "http://" + ip + ":" + port + "/" + token;
            var cts = new CancellationTokenSource();
            string safe = string.IsNullOrWhiteSpace(name) ? "X-ray" : name;
            Task.Run(() => Serve(listener, token, jpg, safe, cts.Token));
            try
            {
                using (var f = new Form { Text = "To phone", StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(420, 520), BackColor = Color.White, Font = Theme.UiFont, AutoScaleMode = AutoScaleMode.Dpi })
                {
                    var qr = new PictureBox { Image = Qr(url), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(60, 20, 300, 300) };
                    var t = new Label { Text = "Scan with the phone's camera", Font = new Font("Segoe UI Semibold", 13f), AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(10, 330, 400, 30) };
                    var s = new Label { Text = "The phone must be on the same Wi-Fi as this PC. Then press and hold the picture to save or share it (WhatsApp…).\nIf Windows asks whether Elhattab X-Ray may use the network, tick Private networks and allow it.", ForeColor = Color.DimGray, AutoSize = false, TextAlign = ContentAlignment.TopCenter, Bounds = new Rectangle(20, 364, 380, 90) };
                    var u = new TextBox { Text = url, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Color.Gray, TextAlign = HorizontalAlignment.Center, Bounds = new Rectangle(20, 456, 380, 20) };
                    var close = Theme.Btn("Done", (a, b) => f.Close(), 110, true); close.Location = new Point(155, 478);
                    f.Controls.AddRange(new Control[] { qr, t, s, u, close });
                    f.ShowDialog(owner);
                    if (qr.Image != null) qr.Image.Dispose();
                }
            }
            finally { cts.Cancel(); try { listener.Stop(); } catch { } }
        }

        static Image Qr(string text)
        {
            using (var gen = new QRCoder.QRCodeGenerator())
            using (var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M))
            {
                var png = new QRCoder.PngByteQRCode(data).GetGraphic(12, new byte[] { 31, 45, 37 }, new byte[] { 255, 255, 255 });
                using (var ms = new MemoryStream(png)) return new Bitmap(Image.FromStream(ms));
            }
        }

        static string LocalIp()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .OrderBy(n => n.GetIPProperties().GatewayAddresses.Count > 0 ? 0 : 1))
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !a.Address.ToString().StartsWith("169.254."))
                            return a.Address.ToString();
            }
            catch { }
            return null;
        }

        static async Task Serve(TcpListener l, string token, byte[] jpg, string name, CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await l.AcceptTcpClientAsync(); } catch { return; }
                var _ = Task.Run(() => Handle(c, token, jpg, name));
            }
        }

        static void Handle(TcpClient c, string token, byte[] jpg, string name)
        {
            using (c)
            using (var s = c.GetStream())
            {
                try
                {
                    s.ReadTimeout = 5000;
                    var buf = new byte[4096]; int n = s.Read(buf, 0, buf.Length);
                    string req = Encoding.ASCII.GetString(buf, 0, Math.Max(0, n));
                    string path = req.Split(' ').Length > 1 ? req.Split(' ')[1] : "/";
                    string fileName = Uri.EscapeDataString(name + ".jpg");
                    if (path == "/" + token)
                    {
                        string html = "<!doctype html><html><head><meta name=viewport content='width=device-width,initial-scale=1'><title>X-ray</title>" +
                            "<style>body{margin:0;background:#1f2d25;color:#f8f3e4;font-family:sans-serif;text-align:center}img{max-width:100%;display:block;margin:0 auto}" +
                            "a{display:inline-block;margin:16px;padding:12px 22px;border-radius:24px;background:#c2a44d;color:#1f2d25;text-decoration:none;font-weight:bold}</style></head><body>" +
                            "<p>" + WebUtility.HtmlEncode(name) + "</p><img src='/" + token + ".jpg'><a href='/" + token + ".jpg' download='" + WebUtility.HtmlEncode(name) + ".jpg'>Save picture</a>" +
                            "<p style='color:#c2a44d;font-size:13px'>Elhattab Dental Clinic</p></body></html>";
                        Send(s, "200 OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html), null);
                    }
                    else if (path == "/" + token + ".jpg") Send(s, "200 OK", "image/jpeg", jpg, "inline; filename=\"" + fileName + "\"");
                    else Send(s, "404 Not Found", "text/plain", Encoding.ASCII.GetBytes("Not found"), null);
                }
                catch { }
            }
        }

        static void Send(Stream s, string status, string type, byte[] body, string disp)
        {
            var h = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n" +
                    (disp != null ? "Content-Disposition: " + disp + "\r\n" : "") + "\r\n";
            var hb = Encoding.ASCII.GetBytes(h);
            s.Write(hb, 0, hb.Length); s.Write(body, 0, body.Length); s.Flush();
        }
    }
}
