using CapFrameX.Contracts.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Input;

namespace CapFrameX.Hotkey
{
	public class CXHotkey
	{

        public Key Key { get; }

		public ModifierKeys Modifiers { get; }

        public CXHotkey(Key defaultKey)
		{
			Key = defaultKey;
			Modifiers = ModifierKeys.None;
		}

		public CXHotkey(Key key, ModifierKeys modifiers)
		{
			Key = key;
			Modifiers = modifiers;
		}

		public override string ToString()
		{
			var str = new StringBuilder();

			if (Modifiers.HasFlag(ModifierKeys.Control))
				str.Append("Control+");
			if (Modifiers.HasFlag(ModifierKeys.Shift))
				str.Append("Shift+");
			if (Modifiers.HasFlag(ModifierKeys.Alt))
				str.Append("Alt+");
			if (Modifiers.HasFlag(ModifierKeys.Windows))
				str.Append("Win+");

			str.Append(Key);

			return str.ToString();
		}

        public static CXHotkey Create(string[] keyStrings, Key defaultKey, ModifierKeys modifierKey = ModifierKeys.None)
        {
            // An explicitly empty setting disables the hotkey. It must not fall back to a default.
            if (keyStrings.Length == 1 && keyStrings[0] == string.Empty)
                return null;

            CXHotkey hotkey = new CXHotkey(defaultKey, modifierKey);

            if (keyStrings.Length == 1)
            {
                var key = (Key)Enum.Parse(typeof(Key), keyStrings[0], true);
                hotkey = new CXHotkey(key, ModifierKeys.None);
            }
            else if (keyStrings.Length == 2)
            {
                var keyModifier = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[0], true);
                var key = (Key)Enum.Parse(typeof(Key), keyStrings[1], true);

                hotkey = new CXHotkey(key, keyModifier);
            }
            else if (keyStrings.Length == 3)
            {
                var keyModifierA = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[0], true);
                var keyModifierB = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[1], true);
                var key = (Key)Enum.Parse(typeof(Key), keyStrings[2], true);

                hotkey = new CXHotkey(key, keyModifierA | keyModifierB);
            }

            return hotkey;
        }

        /// <summary>
        /// Whether the key moves the keyboard focus to the next or previous control. A box that takes the
        /// pressed key as a hotkey has to pass it on; Tab with another modifier still is a hotkey.
        /// </summary>
        public static bool MovesFocus(Key key, ModifierKeys modifiers)
            => key == Key.Tab && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift);

        public static bool IsValidSetting(string hotkeyString)
        {
            return hotkeyString == string.Empty || IsValidHotkey(hotkeyString);
        }

        public static bool IsValidHotkey(string hotkeyString)
        {
            if (string.IsNullOrWhiteSpace(hotkeyString))
                return false;

            var keyStrings = hotkeyString.Split('+');

            bool isValid = true;
            CXHotkey captureHotkey;
            try
            {
                if (keyStrings.Length == 1)
                {
                    var key = (Key)Enum.Parse(typeof(Key), keyStrings[0], true);

                    captureHotkey = new CXHotkey(key, ModifierKeys.None);
                }
                else if (keyStrings.Length == 2)
                {
                    var keyModifier = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[0], true);
                    var key = (Key)Enum.Parse(typeof(Key), keyStrings[1], true);

                    captureHotkey = new CXHotkey(key, keyModifier);
                }
                else if (keyStrings.Length == 3)
                {
                    var keyModifierA = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[0], true);
                    var keyModifierB = (ModifierKeys)Enum.Parse(typeof(ModifierKeys), keyStrings[1], true);

                    var key = (Key)Enum.Parse(typeof(Key), keyStrings[2], true);

                    captureHotkey = new CXHotkey(key, keyModifierA | keyModifierB);
                }
                else isValid = false;
            }
            catch { isValid = false; }

            return isValid;
        }
    }
}
