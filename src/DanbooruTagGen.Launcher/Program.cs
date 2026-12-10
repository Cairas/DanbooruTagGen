using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace DanbooruTagGen.Launcher
{
    internal static class Program
    {
        private const string Title = "DanbooruTagGen";
        private const string PrintTargetOption = "--print-target";
        private const string TargetRelativePath = @"src\DanbooruTagGen.App\bin\Release\net10.0-windows\DanbooruTagGen.App.exe";
        private const string MissingTargetMessage = "실행할 빌드가 없습니다. 폴더의 Build.cmd를 먼저 실행하세요.\n\n";

        [STAThread]
        private static int Main(string[] args)
        {
            bool printTarget = args.Length == 1 && args[0] == PrintTargetOption;
            try
            {
                // 현재 폴더가 아니라 실행기 자신의 위치를 기준으로 찾아야 바로가기·다른 폴더에서 불러도 같은 앱이 열린다.
                string target = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, TargetRelativePath);
                if (!File.Exists(target)) throw new FileNotFoundException(MissingTargetMessage + target);
                if (printTarget)
                {
                    Console.Out.WriteLine(target);
                    return 0;
                }

                // 셸로 띄워 핸들을 물려주지 않는다. 물려주면 실행기를 부른 쪽이 앱이 끝날 때까지 기다리게 된다.
                using (Process.Start(new ProcessStartInfo(target)
                {
                    WorkingDirectory = Path.GetDirectoryName(target)!,
                    UseShellExecute = true
                }))
                {
                }
                return 0;
            }
            catch (Exception exception) when (exception is IOException || exception is Win32Exception || exception is UnauthorizedAccessException)
            {
                if (printTarget) Console.Error.WriteLine(exception.Message);
                else MessageBox.Show(exception.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
