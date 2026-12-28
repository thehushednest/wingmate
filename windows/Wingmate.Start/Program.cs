using System.Diagnostics;

// wingmate.exe is a console program, because AI apps talk to it that way. The Start menu opens this one instead,
// which starts it without a black console window.
var exe = Path.Combine(AppContext.BaseDirectory, "wingmate.exe");
if (!File.Exists(exe)) return 1;
using var p = Process.Start(new ProcessStartInfo(exe, "app") { UseShellExecute = false, CreateNoWindow = true });
return 0;
