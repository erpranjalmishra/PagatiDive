using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PagatiDive {
internal static class A11yBehavior {
    const int MaxLabelLength = 64;

    static readonly DependencyProperty AttachedProperty = DependencyProperty.RegisterAttached(
        "Attached", typeof(bool), typeof(A11yBehavior), new PropertyMetadata(false));

    static readonly DependencyProperty IsAutoNamedProperty = DependencyProperty.RegisterAttached(
        "IsAutoNamed", typeof(bool), typeof(A11yBehavior), new PropertyMetadata(false));

    static readonly DependencyProperty ContentWatchedProperty = DependencyProperty.RegisterAttached(
        "ContentWatched", typeof(bool), typeof(A11yBehavior), new PropertyMetadata(false));

    static readonly Dictionary<char, string> FallbackGlyphNames = new Dictionary<char, string> {
        { '\uE711', "Cancel" },
        { '\uE8BB', "Close" },
        { '\uE921', "Minimize" },
        { '\uE713', "Settings" },
        { '\uE710', "New task" },
        { '\uE70E', "Compact view" },
        { '\uE70D', "Expand view" }
    };

    internal static void Attach(Window window) {
        if (window == null || (bool)window.GetValue(AttachedProperty)) return;
        window.SetValue(AttachedProperty, true);

        var listeners = new List<KeyValuePair<Button, EventHandler>>();
        bool walked = false;

        Action runWalk = delegate {
            if (walked) return;
            walked = true;
            ApplyToTree(window, listeners);
        };

        window.Loaded += delegate { runWalk(); };
        window.Closed += delegate {
            var dpd = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(Button));
            if (dpd != null) {
                for (int i = 0; i < listeners.Count; i++) {
                    dpd.RemoveValueChanged(listeners[i].Key, listeners[i].Value);
                }
            }
            listeners.Clear();
        };

        if (window.IsLoaded) runWalk();
    }

    internal static void ApplyToTree(DependencyObject root, List<KeyValuePair<Button, EventHandler>> listeners) {
        if (root == null) return;
        var visited = new HashSet<DependencyObject>();
        Walk(root, visited, delegate(DependencyObject node) {
            var button = node as Button;
            if (button != null) {
                ProcessButton(button, listeners);
                return;
            }
            if (node is TextBox || node is PasswordBox || node is ComboBox) {
                ProcessInput((FrameworkElement)node);
            }
        });
    }

    internal static bool IsPuaGlyph(object content) {
        var text = content as string;
        if (text == null || text.Length != 1) return false;
        char c = text[0];
        return c >= '\uE000' && c <= '\uF8FF';
    }

    internal static string NameFromTooltip(object toolTip) {
        var text = toolTip as string;
        if (String.IsNullOrWhiteSpace(text)) return "";
        string trimmed = text.Trim();
        // Trim trailing parenthetical shortcut hints (e.g. "Hide to tray (Ctrl+Q...)")
        // so screen readers announce a concise UIA Name instead of repeating verbose HelpText.
        int paren = trimmed.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0 && trimmed.EndsWith(")", StringComparison.Ordinal)) {
            trimmed = trimmed.Substring(0, paren).Trim();
        }
        return trimmed;
    }

    internal static bool IsShortLabelText(string text) {
        if (String.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxLabelLength) return false;
        if (trimmed.IndexOf('\r') >= 0 || trimmed.IndexOf('\n') >= 0) return false;
        if (trimmed.Length == 1 && IsPuaGlyph(trimmed)) return false;
        // Skip sentences and multi-sentence helper/description paragraphs.
        char last = trimmed[trimmed.Length - 1];
        if (last == '.' || last == '!' || last == '?') return false;
        if (trimmed.IndexOf(". ", StringComparison.Ordinal) >= 0 ||
            trimmed.IndexOf("! ", StringComparison.Ordinal) >= 0 ||
            trimmed.IndexOf("? ", StringComparison.Ordinal) >= 0) return false;
        return true;
    }

    static string ResolvePuaButtonName(Button button) {
        var text = button.Content as string;
        if (text == null || text.Length != 1) return "";
        char glyph = text[0];
        string tip = NameFromTooltip(button.ToolTip);
        // Handle dynamic collapse/expand chevron toggles whose static ToolTip stays "Compact view".
        if (glyph == '\uE70D' && (tip.Length == 0 || String.Equals(tip, "Compact view", StringComparison.OrdinalIgnoreCase))) {
            return "Expand view";
        }
        if (tip.Length > 0) return tip;
        string fallback;
        if (FallbackGlyphNames.TryGetValue(glyph, out fallback)) return fallback;
        return "";
    }

    static void ProcessButton(Button button, List<KeyValuePair<Button, EventHandler>> listeners) {
        if (!IsPuaGlyph(button.Content)) return;
        UpdatePuaButtonName(button);
        if ((bool)button.GetValue(ContentWatchedProperty)) return;
        button.SetValue(ContentWatchedProperty, true);

        var dpd = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(Button));
        if (dpd == null) return;
        EventHandler handler = delegate { UpdatePuaButtonName(button); };
        dpd.AddValueChanged(button, handler);
        if (listeners != null) {
            listeners.Add(new KeyValuePair<Button, EventHandler>(button, handler));
        }
    }

    static void UpdatePuaButtonName(Button button) {
        string existing = AutomationProperties.GetName(button);
        bool autoNamed = (bool)button.GetValue(IsAutoNamedProperty);
        if (!String.IsNullOrWhiteSpace(existing) && !autoNamed) return;

        if (IsPuaGlyph(button.Content)) {
            string name = ResolvePuaButtonName(button);
            if (!String.IsNullOrWhiteSpace(name)) {
                AutomationProperties.SetName(button, name);
                button.SetValue(IsAutoNamedProperty, true);
            }
        } else if (autoNamed) {
            button.ClearValue(AutomationProperties.NameProperty);
            button.SetValue(IsAutoNamedProperty, false);
        }
    }

    static void ProcessInput(FrameworkElement input) {
        if (!String.IsNullOrWhiteSpace(AutomationProperties.GetName(input))) return;
        if (AutomationProperties.GetLabeledBy(input) != null) return;

        TextBlock label = FindPrecedingLabel(input);
        if (label != null) {
            AutomationProperties.SetLabeledBy(input, label);
        }
    }

    static TextBlock FindPrecedingLabel(FrameworkElement element) {
        DependencyObject parent = LogicalTreeHelper.GetParent(element);
        if (parent == null && element is Visual) {
            parent = VisualTreeHelper.GetParent(element);
        }
        var panel = parent as Panel;
        if (panel == null) return null;

        if (panel is StackPanel || panel is DockPanel) {
            TextBlock direct = PrecedingShortTextBlock(panel, element);
            if (direct != null) return direct;
        }

        var dock = panel as DockPanel;
        if (dock != null) {
            DependencyObject grandParent = LogicalTreeHelper.GetParent(dock);
            if (grandParent == null) {
                grandParent = VisualTreeHelper.GetParent(dock);
            }
            var outerStack = grandParent as StackPanel;
            if (outerStack != null) {
                return PrecedingShortTextBlock(outerStack, dock);
            }
        }

        return null;
    }

    static TextBlock PrecedingShortTextBlock(Panel panel, UIElement child) {
        int idx = panel.Children.IndexOf(child);
        if (idx <= 0) return null;
        var tb = panel.Children[idx - 1] as TextBlock;
        if (tb != null && IsShortLabelText(tb.Text)) return tb;
        return null;
    }

    internal static List<string> FindUnnamedFocusableControls(DependencyObject root) {
        var unnamed = new List<string>();
        if (root == null) return unnamed;
        var visited = new HashSet<DependencyObject>();
        Walk(root, visited, delegate(DependencyObject node) {
            var ctrl = node as Control;
            if (ctrl == null || !ctrl.Focusable) return;
            if (ctrl is ButtonBase) {
                if (!HasReadableButtonName((ButtonBase)ctrl)) {
                    unnamed.Add(DescribeControl(ctrl));
                }
            } else if (ctrl is TextBox || ctrl is PasswordBox || ctrl is ComboBox) {
                if (!HasAccessibleInputName(ctrl)) {
                    unnamed.Add(DescribeControl(ctrl));
                }
            }
        });
        return unnamed;
    }

    static bool HasReadableButtonName(ButtonBase button) {
        string autoName = AutomationProperties.GetName(button);
        if (!String.IsNullOrWhiteSpace(autoName) && !IsPuaGlyph(autoName.Trim())) return true;
        UIElement labeledBy = AutomationProperties.GetLabeledBy(button);
        if (labeledBy != null && HasReadableElementText(labeledBy)) return true;
        return HasReadableContent(button.Content);
    }

    static bool HasAccessibleInputName(DependencyObject input) {
        string autoName = AutomationProperties.GetName(input);
        if (!String.IsNullOrWhiteSpace(autoName) && !IsPuaGlyph(autoName.Trim())) return true;
        UIElement labeledBy = AutomationProperties.GetLabeledBy(input);
        if (labeledBy != null && HasReadableElementText(labeledBy)) return true;
        return false;
    }

    static bool HasReadableElementText(UIElement element) {
        var tb = element as TextBlock;
        if (tb != null) {
            string t = tb.Text == null ? "" : tb.Text.Trim();
            return t.Length > 0 && !IsPuaGlyph(t);
        }
        var cc = element as ContentControl;
        if (cc != null) return HasReadableContent(cc.Content);
        return !String.IsNullOrWhiteSpace(AutomationProperties.GetName(element));
    }

    static bool HasReadableContent(object content) {
        if (content == null) return false;
        var text = content as string;
        if (text != null) {
            string t = text.Trim();
            return t.Length > 0 && !IsPuaGlyph(t);
        }
        var dep = content as DependencyObject;
        if (dep == null) return !String.IsNullOrWhiteSpace(content.ToString());

        bool found = false;
        var seen = new HashSet<DependencyObject>();
        Walk(dep, seen, delegate(DependencyObject child) {
            if (found) return;
            var tb = child as TextBlock;
            if (tb != null && !String.IsNullOrWhiteSpace(tb.Text)) {
                string t = tb.Text.Trim();
                if (t.Length > 0 && !IsPuaGlyph(t)) found = true;
            }
        });
        return found;
    }

    static string DescribeControl(Control ctrl) {
        string name = String.IsNullOrEmpty(ctrl.Name) ? "(unnamed)" : ctrl.Name;
        return ctrl.GetType().Name + ":" + name;
    }

    static void Walk(DependencyObject node, HashSet<DependencyObject> visited, Action<DependencyObject> visitor) {
        if (node == null || !visited.Add(node)) return;
        visitor(node);

        foreach (object child in LogicalTreeHelper.GetChildren(node)) {
            var dep = child as DependencyObject;
            if (dep != null) Walk(dep, visited, visitor);
        }

        if (node is Visual) {
            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++) {
                DependencyObject child = VisualTreeHelper.GetChild(node, i);
                if (child != null) Walk(child, visited, visitor);
            }
        }
    }
}
}
