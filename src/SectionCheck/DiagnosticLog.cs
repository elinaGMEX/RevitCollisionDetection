using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SectionCheck
{
    internal static class DiagnosticLog
    {
        static readonly Queue<string> messages = new Queue<string>();
        static readonly object gate = new object();

        public static void Record(string operation, Exception error)
        {
            string message = operation + ": " + error.GetType().Name + ": " + error.Message;
            Trace.TraceWarning(message);
            lock (gate)
            {
                if (messages.Count >= 100)
                    messages.Dequeue();
                messages.Enqueue(message);
            }
        }

        public static string[] Drain()
        {
            lock (gate)
            {
                var values = messages.ToArray();
                messages.Clear();
                return values;
            }
        }
    }
}
