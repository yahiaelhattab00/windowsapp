using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ElhattabPortals
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2

            bool created;
            using (var mutex = new Mutex(true, "ElhattabPortals.SingleInstance", out created))
            {
                if (!created) return;                                            // already open
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}
