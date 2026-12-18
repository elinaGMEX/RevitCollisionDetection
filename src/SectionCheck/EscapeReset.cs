using System;
using System.Runtime.InteropServices;
using Autodesk.Revit.UI;

namespace SectionCheck
{
    // Thread-local message hook: no global keyboard capture, no swallowed Revit keys.
    internal sealed class EscapeReset : IExternalEventHandler
    {
        static EscapeReset instance;
        ExternalEvent externalEvent;
        IntPtr hook;
        HookProc callback;
        string lastError;
        public static bool IsRunning
        {
            get { return instance != null; }
        }
        public static bool IsPending
        {
            get { return instance != null && instance.externalEvent.IsPending; }
        }
        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        struct Message
        {
            public IntPtr Hwnd;
            public uint Id;
            public UIntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X,
                Y;
            public uint Private;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        public static void Start()
        {
            if (instance != null)
                return;
            var handler = new EscapeReset();
            handler.externalEvent = ExternalEvent.Create(handler);
            handler.callback = handler.OnMessage;
            handler.hook = SetWindowsHookEx(3, handler.callback, IntPtr.Zero, GetCurrentThreadId());
            if (handler.hook == IntPtr.Zero)
            {
                handler.externalEvent.Dispose();
                throw new System.ComponentModel.Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Не удалось включить сброс показа по Escape"
                );
            }
            instance = handler;
        }

        IntPtr OnMessage(int code, IntPtr removed, IntPtr data)
        {
            try
            {
                if (code >= 0 && removed == new IntPtr(1) && Visualization.HasDisplay)
                {
                    var msg = (Message)Marshal.PtrToStructure(data, typeof(Message));
                    if (msg.Id == 0x100 && msg.WParam.ToUInt64() == 27)
                        externalEvent.Raise();
                }
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
            return CallNextHookEx(hook, code, removed, data);
        }

        public void Execute(UIApplication app)
        {
            if (app.ActiveUIDocument == null)
                return;
            if (lastError != null)
            {
                CheckController.DisplayError(
                    app.ActiveUIDocument.Document,
                    "Не удалось обработать Escape: " + lastError
                );
                lastError = null;
            }
            try
            {
                Visualization.Clear(app.ActiveUIDocument.Document);
                CheckController.DisplayCleared(app.ActiveUIDocument.Document);
            }
            catch (Exception ex)
            {
                Autodesk.Revit.UI.TaskDialog.Show(
                    "Сброс подсветки",
                    "Не удалось сбросить подсветку: " + ex.Message
                );
            }
        }

        public string GetName()
        {
            return "Сброс показа коллизии по Escape";
        }

        public static void Stop()
        {
            if (instance == null)
                return;
            if (instance.externalEvent.IsPending)
                throw new InvalidOperationException("Дождитесь завершения сброса подсветки.");
            if (!UnhookWindowsHookEx(instance.hook))
                throw new System.ComponentModel.Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "Не удалось освободить обработчик Escape."
                );
            instance.externalEvent.Dispose();
            instance = null;
        }
    }
}
