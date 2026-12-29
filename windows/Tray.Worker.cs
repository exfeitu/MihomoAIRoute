using System;
using System.Diagnostics;

// 同一个窗口只处理当前通道的回复，后台看护由 Rust 托盘负责。
partial class RouteTray {
    void OnWorkerMessage(Process source, Action handle) {
        if (IsDisposed) return;
        if (remote && !InvokeRequired) { handle(); return; }
        try {
            BeginInvoke((Action)(() => {
                if (!IsDisposed && child == source) handle();
            }));
        } catch (InvalidOperationException) { } // 退出时窗口句柄可能已经释放。
    }
}
