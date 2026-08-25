using System;
using System.Reflection;

namespace DuplicantStatusBar.UI
{
    internal static class ProfilerMarkers
    {
        private const string Owner = "DuplicantStatusBar";

        private static bool initialized;
        private static bool available;
        private static Func<bool> isEnabled;
        private static Func<string, string, long> begin;
        private static Action<string, string, long> end;
        private static Action<string, string, double> increment;
        private static Action<string, string, double> addValue;

        public static long Begin(string marker)
        {
            if (!IsEnabled())
                return 0;

            try
            {
                return begin(Owner, marker);
            }
            catch
            {
                Disable();
                return 0;
            }
        }

        public static void End(string marker, long startTimestamp)
        {
            if (startTimestamp <= 0 || !IsEnabled())
                return;

            try
            {
                end(Owner, marker, startTimestamp);
            }
            catch
            {
                Disable();
            }
        }

        public static void Increment(string marker, double amount = 1.0)
        {
            if (!IsEnabled())
                return;

            try
            {
                increment(Owner, marker, amount);
            }
            catch
            {
                Disable();
            }
        }

        public static void AddValue(string marker, double value)
        {
            if (!IsEnabled())
                return;

            try
            {
                addValue(Owner, marker, value);
            }
            catch
            {
                Disable();
            }
        }

        private static bool IsEnabled()
        {
            EnsureInitialized();
            if (!available)
                return false;

            try
            {
                return isEnabled();
            }
            catch
            {
                Disable();
                return false;
            }
        }

        private static void EnsureInitialized()
        {
            if (initialized)
                return;

            initialized = true;
            try
            {
                Type type = Type.GetType("OniProfiler.CustomProfilerMarkers, OniProfiler");
                if (type == null)
                    return;

                isEnabled = (Func<bool>)Delegate.CreateDelegate(
                    typeof(Func<bool>),
                    type.GetProperty("IsEnabled", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod());
                begin = (Func<string, string, long>)Delegate.CreateDelegate(
                    typeof(Func<string, string, long>),
                    type.GetMethod("Begin", BindingFlags.Public | BindingFlags.Static));
                end = (Action<string, string, long>)Delegate.CreateDelegate(
                    typeof(Action<string, string, long>),
                    type.GetMethod("End", BindingFlags.Public | BindingFlags.Static));
                increment = (Action<string, string, double>)Delegate.CreateDelegate(
                    typeof(Action<string, string, double>),
                    type.GetMethod("Increment", BindingFlags.Public | BindingFlags.Static));
                addValue = (Action<string, string, double>)Delegate.CreateDelegate(
                    typeof(Action<string, string, double>),
                    type.GetMethod("AddValue", BindingFlags.Public | BindingFlags.Static));

                available = isEnabled != null && begin != null && end != null && increment != null && addValue != null;
            }
            catch
            {
                Disable();
            }
        }

        private static void Disable()
        {
            available = false;
            isEnabled = null;
            begin = null;
            end = null;
            increment = null;
            addValue = null;
        }
    }
}
