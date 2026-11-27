using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Telekinesis
{
    internal static class Mci
    {
        [DllImport("winmm.dll", CharSet = CharSet.Ansi, EntryPoint = "mciSendStringA")]
        private static extern int mciSendString(string cmd, StringBuilder buf, int bufSize, IntPtr cb);

        public static string LastError;

        private static int Send(string cmd)
        {
            try
            {
                var buf = new StringBuilder(256);
                var result = mciSendString(cmd, buf, buf.Capacity, IntPtr.Zero);
                if (result != 0) LastError = cmd + " -> " + result;
                return result;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return -1;
            }
        }

        public static bool Open(string alias, string path, float volume)
        {
            Send("close " + alias);
            if (Send("open \"" + path + "\" type waveaudio alias " + alias) != 0) return false;

            var v = volume;
            if (v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            Send("setaudio " + alias + " volume to " + (int)Math.Round(v * 1000f));
            return true;
        }

        public static bool Play(string alias)
        {
            if (Send("seek " + alias + " to start") != 0) return false;
            return Send("play " + alias) == 0;
        }

        public static void Close(string alias)
        {
            Send("close " + alias);
        }
    }
}
