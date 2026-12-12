using System.Collections.Generic;
using DuplicantStatusBar.API.Experimental;
using DuplicantStatusBar.API.Internal;
using DuplicantStatusBar.Data;

namespace DuplicantStatusBar.UI
{
    // Shared by the portrait and tooltip. A built-in wins ties with custom
    // registrations. Overjoyed has its own border instead of a badge.
    internal struct AlertOrder
    {
        private readonly uint mask;
        private readonly AlertRegistration[] custom;
        private readonly Dictionary<string, bool> states;
        private int builtinIndex;
        private int customIndex;

        internal AlertOrder(uint mask, Dictionary<string, bool> registrations)
        {
            this.mask = mask;
            states = registrations;
            custom = registrations == null ? null : AlertRegistry.PriorityOrder;
            builtinIndex = customIndex = 0;
        }

        internal bool Next(out AlertType type, out AlertRegistration registration)
        {
            var priority = DupeSnapshot.AlertPriority;
            while (builtinIndex < priority.Length && (mask & (1u << (int)priority[builtinIndex])) == 0)
                builtinIndex++;

            type = AlertType.None;
            registration = null;
            while (custom != null && customIndex < custom.Length &&
                (!states.TryGetValue(custom[customIndex].Id, out bool active) || !active))
                customIndex++;
            if (custom != null && customIndex < custom.Length &&
                (builtinIndex == priority.Length || custom[customIndex].Priority < builtinIndex))
            {
                registration = custom[customIndex++];
                return true;
            }
            if (builtinIndex == priority.Length) return false;
            type = priority[builtinIndex++];
            return true;
        }
    }
}
