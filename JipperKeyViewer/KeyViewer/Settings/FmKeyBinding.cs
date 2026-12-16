using System;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Settings
{
    // KeyBind stores Unity enum names: one name, A+B (all), or A|B (any).
    // Only the importer translates DmNote labels; a literal source label is never split.
    internal sealed class FmKeyBinding
    {
        internal const int MaxMembers = 8;
        private static readonly char[] Separators = { '+', '|' };
        internal readonly string Source;
        internal readonly string DisplayName;
        private readonly KeyCode single;
        private readonly KeyCode[] members;
        private readonly bool any;

        internal bool IsBound => single != KeyCode.None || members != null;

        internal FmKeyBinding(FmNode node)
        {
            Source = node.KeyBind;
            if (string.IsNullOrEmpty(Source) || Source.IndexOfAny(Separators) < 0)
            {
                single = KeyViewer.CustomNodeKeyCode(node);
                DisplayName = KeyViewer.KeyToString(single);
                return;
            }

            DisplayName = KeyViewer.KeyToString(KeyCode.None);
            any = Source.IndexOf('|') >= 0;
            if (any && Source.IndexOf('+') >= 0) return;
            string[] names = Source.Split(Separators, MaxMembers + 1);
            if (names.Length > MaxMembers) return;
            var codes = new KeyCode[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (!Enum.TryParse(names[i], true, out KeyCode code) || code == KeyCode.None
                    || !Enum.IsDefined(typeof(KeyCode), code) || names[i].IndexOf(',') >= 0
                    || Array.IndexOf(codes, code, 0, i) >= 0) return;
                codes[i] = code;
                names[i] = KeyViewer.KeyToString(code);
            }
            members = codes;
            DisplayName = string.Join(any ? "/" : "+", names);
        }

        // A held any-slot stays lit, but each newly held member is a separate press.
        // An all-slot has one press each time it becomes complete.
        internal bool Sample(Func<KeyCode, bool> isHeld, ref int previousMask, out int presses)
        {
            if (members == null)
            {
                bool down = single != KeyCode.None && isHeld(single);
                presses = down && previousMask == 0 ? 1 : 0;
                previousMask = down ? 1 : 0;
                return down;
            }

            int mask = 0;
            presses = 0;
            for (int i = 0; i < members.Length; i++)
            {
                if (!isHeld(members[i])) continue;
                int bit = 1 << i;
                mask |= bit;
                if ((previousMask & bit) == 0) presses++;
            }
            int full = (1 << members.Length) - 1;
            if (!any) presses = mask == full && previousMask != full ? 1 : 0;
            previousMask = mask;
            return any ? mask != 0 : mask == full;
        }

        // Capturing an existing member can switch the match mode without duplicating it.
        internal string WithMember(KeyCode code, bool matchAny)
        {
            if (!IsBound || code == KeyCode.None) return null;
            char separator = matchAny ? '|' : '+';
            bool contains = members == null ? single == code : Array.IndexOf(members, code) >= 0;
            string binding = Source.Replace(matchAny ? '+' : '|', separator);
            if (contains) return members != null && matchAny != any ? binding : null;
            if (members?.Length == MaxMembers) return null;
            return binding + separator + code;
        }
    }
}
