using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskPulse
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            bool waitPrev = args != null && args.Contains("--wait");
            bool isNew;
            bool ownsMutex = false;
            using (var m = new Mutex(true, "DeskPulse_SingleInstance_Mutex", out isNew))
            {
                ownsMutex = isNew;
                try
                {
                    if (!isNew)
                    {
                        if (!waitPrev)
                        {
                            // Signal existing instance to surface the panel
                            try
                            {
                                using (var ev = EventWaitHandle.OpenExisting(DeskManager.WakeEventName))
                                    ev.Set();
                            }
                            catch { }
                            return;
                        }
                        try { ownsMutex = m.WaitOne(4000); }
                        catch (AbandonedMutexException) { ownsMutex = true; }
                        if (!ownsMutex) return;
                    }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new DeskManager());
                }
                finally
                {
                    if (ownsMutex) { try { m.ReleaseMutex(); } catch { } }
                }
            }
        }
    }
}
