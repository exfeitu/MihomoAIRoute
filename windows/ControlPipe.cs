using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class RouteStatus {
    public int pid, workerPid;
    public string version, state, meter, error;
    public string bindingCode, reason, nextStep;
    public bool paused, busy, visible;
}

internal enum RouteCommand : byte {
    Status = 1, Stop, Show, Hide, Traffic, Pause, Resume, MeterPause, MeterResume, Top, Full
}

internal sealed class ControlPipe : IDisposable {
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    NamedPipeServerStream listener;
    bool closed;

    internal static string Name(int pid) { return "MihomoAIRoute.control.v1." + pid; }

    // Called from the WinForms thread. Its synchronization context serializes
    // commands with regular tray actions, including the existing Quit path.
    internal async void Listen(Func<RouteCommand, RouteStatus> handle) {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        using (var identity = WindowsIdentity.GetCurrent()) {
            security.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        }
        int pid = Process.GetCurrentProcess().Id;
        while (!closed) {
            bool retry = false;
            try {
                using (listener = new NamedPipeServerStream(Name(pid), PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1024, 4096, security)) {
                    await listener.WaitForConnectionAsync();
                    var command = new byte[1];
                    var read = listener.ReadAsync(command, 0, 1);
                    if (await Task.WhenAny(read, Task.Delay(2000)) != read || await read != 1 || closed) continue;
                    var result = handle((RouteCommand)command[0]);
                    var bytes = Encoding.UTF8.GetBytes(json.Serialize(result) + "\n");
                    await listener.WriteAsync(bytes, 0, bytes.Length);
                }
            } catch (ObjectDisposedException) {
                if (closed) return;
            } catch (IOException) {
                retry = true;
            } catch (UnauthorizedAccessException) {
                return;
            }
            if (retry && !closed) await Task.Delay(100);
        }
    }

    public void Dispose() {
        closed = true;
        if (listener != null) listener.Dispose();
    }
}
