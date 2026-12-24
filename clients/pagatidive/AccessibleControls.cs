using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PagatiDive {
public class IconButton : Button {
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        "Glyph",
        typeof(string),
        typeof(IconButton),
        new PropertyMetadata("", OnGlyphChanged));

    public static readonly DependencyProperty AccessibleNameProperty = DependencyProperty.Register(
        "AccessibleName",
        typeof(string),
        typeof(IconButton),
        new PropertyMetadata("", OnAccessibleNameChanged));

    public string Glyph {
        get { return (string)GetValue(GlyphProperty); }
        set { SetValue(GlyphProperty, value); }
    }

    public string AccessibleName {
        get { return (string)GetValue(AccessibleNameProperty); }
        set { SetValue(AccessibleNameProperty, value); }
    }

    static void OnGlyphChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var btn = d as IconButton;
        if (btn == null) return;
        btn.Content = (string)e.NewValue ?? "";
    }

    static void OnAccessibleNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var btn = d as IconButton;
        if (btn == null) return;
        string oldName = (string)e.OldValue ?? "";
        string newName = (string)e.NewValue ?? "";
        AutomationProperties.SetName(btn, newName);
        var peer = UIElementAutomationPeer.FromElement(btn);
        if (peer != null && !String.Equals(oldName, newName, StringComparison.Ordinal)) {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, newName);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() {
        return new IconButtonAutomationPeer(this);
    }
}

public class IconButtonAutomationPeer : ButtonAutomationPeer {
    public IconButtonAutomationPeer(IconButton owner) : base(owner) { }

    protected override string GetNameCore() {
        var icon = (IconButton)Owner;
        string name = icon.AccessibleName;
        if (!String.IsNullOrWhiteSpace(name) && !AccessibleControls.ContainsPrivateUseGlyph(name)) {
            return name.Trim();
        }
        string autoName = AutomationProperties.GetName(icon);
        if (!String.IsNullOrWhiteSpace(autoName) && !AccessibleControls.ContainsPrivateUseGlyph(autoName)) {
            return autoName.Trim();
        }
        string tip = icon.ToolTip as string;
        if (!String.IsNullOrWhiteSpace(tip) && !AccessibleControls.ContainsPrivateUseGlyph(tip)) {
            return tip.Trim();
        }
        string baseName = base.GetNameCore();
        if (!String.IsNullOrWhiteSpace(baseName) && !AccessibleControls.ContainsPrivateUseGlyph(baseName)) {
            return baseName.Trim();
        }
        if (!String.IsNullOrWhiteSpace(icon.Name)) {
            return icon.Name;
        }
        return "Button";
    }

    protected override string GetHelpTextCore() {
        string help = base.GetHelpTextCore();
        if (String.IsNullOrWhiteSpace(help)) return "";
        string name = GetNameCore();
        if (!String.IsNullOrWhiteSpace(name) &&
            String.Equals(help.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) {
            return "";
        }
        return help;
    }
}

public class LabeledField : ContentControl {
    static readonly Brush DefaultLabelBrush = CreateFrozenBrush(203, 213, 225);
    static readonly Brush DefaultHelpBrush = CreateFrozenBrush(148, 163, 184);

    public static readonly DependencyProperty LabelTextProperty = DependencyProperty.Register(
        "LabelText",
        typeof(string),
        typeof(LabeledField),
        new PropertyMetadata("", OnFieldPropertyChanged));

    public static readonly DependencyProperty HelpTextProperty = DependencyProperty.Register(
        "HelpText",
        typeof(string),
        typeof(LabeledField),
        new PropertyMetadata("", OnFieldPropertyChanged));

    public static readonly DependencyProperty TargetElementProperty = DependencyProperty.Register(
        "TargetElement",
        typeof(UIElement),
        typeof(LabeledField),
        new PropertyMetadata(null, OnTargetElementChanged));

    public static readonly DependencyProperty LabelForegroundProperty = DependencyProperty.Register(
        "LabelForeground",
        typeof(Brush),
        typeof(LabeledField),
        new PropertyMetadata(DefaultLabelBrush, OnFieldPropertyChanged));

    public static readonly DependencyProperty HelpForegroundProperty = DependencyProperty.Register(
        "HelpForeground",
        typeof(Brush),
        typeof(LabeledField),
        new PropertyMetadata(DefaultHelpBrush, OnFieldPropertyChanged));

    Label _label;
    TextBlock _help;
    UIElement _wiredTarget;
    bool _ownedHelpText;

    public LabeledField() {
        IsTabStop = false;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Template = CreateDefaultTemplate();
        Loaded += OnLoaded;
    }

    public string LabelText {
        get { return (string)GetValue(LabelTextProperty); }
        set { SetValue(LabelTextProperty, value); }
    }

    public string HelpText {
        get { return (string)GetValue(HelpTextProperty); }
        set { SetValue(HelpTextProperty, value); }
    }

    public UIElement TargetElement {
        get { return (UIElement)GetValue(TargetElementProperty); }
        set { SetValue(TargetElementProperty, value); }
    }

    public Brush LabelForeground {
        get { return (Brush)GetValue(LabelForegroundProperty); }
        set { SetValue(LabelForegroundProperty, value); }
    }

    public Brush HelpForeground {
        get { return (Brush)GetValue(HelpForegroundProperty); }
        set { SetValue(HelpForegroundProperty, value); }
    }

    internal Label LabelPart {
        get { return _label; }
    }

    internal UIElement ResolvedTarget {
        get { return TargetElement ?? ResolveTargetElement(Content); }
    }

    static Brush CreateFrozenBrush(byte r, byte g, byte b) {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    static ControlTemplate CreateDefaultTemplate() {
        var template = new ControlTemplate(typeof(LabeledField));
        var root = new FrameworkElementFactory(typeof(StackPanel));

        var label = new FrameworkElementFactory(typeof(Label));
        label.Name = "PART_Label";
        label.SetValue(Control.PaddingProperty, new Thickness(0));
        label.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 5));
        label.SetValue(Control.FontSizeProperty, 12.0);
        label.SetValue(Control.FontWeightProperty, FontWeights.SemiBold);
        label.SetValue(Control.ForegroundProperty, DefaultLabelBrush);
        root.AppendChild(label);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.Name = "PART_Content";
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        root.AppendChild(presenter);

        var help = new FrameworkElementFactory(typeof(TextBlock));
        help.Name = "PART_Help";
        help.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 5, 0, 0));
        help.SetValue(TextBlock.FontSizeProperty, 11.5);
        help.SetValue(TextBlock.ForegroundProperty, DefaultHelpBrush);
        help.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        help.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        root.AppendChild(help);

        template.VisualTree = root;
        return template;
    }

    static void OnFieldPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var field = d as LabeledField;
        if (field != null) field.SyncField();
    }

    static void OnTargetElementChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        var field = d as LabeledField;
        if (field != null) field.SyncField();
    }

    void OnLoaded(object sender, RoutedEventArgs e) {
        SyncField();
    }

    protected override void OnContentChanged(object oldContent, object newContent) {
        base.OnContentChanged(oldContent, newContent);
        SyncField();
    }

    public override void OnApplyTemplate() {
        base.OnApplyTemplate();
        _label = GetTemplateChild("PART_Label") as Label;
        _help = GetTemplateChild("PART_Help") as TextBlock;
        SyncField();
    }

    static UIElement ResolveTargetElement(object content) {
        var direct = content as UIElement;
        if (direct == null) return null;
        if (IsInputControl(direct)) return direct;
        var panel = direct as Panel;
        if (panel != null) {
            foreach (UIElement child in panel.Children) {
                var found = ResolveTargetElement(child);
                if (found != null) return found;
            }
            return null;
        }
        var decorator = direct as Decorator;
        if (decorator != null && decorator.Child != null) {
            return ResolveTargetElement(decorator.Child);
        }
        var contentControl = direct as ContentControl;
        if (contentControl != null && contentControl.Content != null) {
            return ResolveTargetElement(contentControl.Content);
        }
        return direct;
    }

    static bool IsInputControl(UIElement element) {
        return element is TextBoxBase
            || element is PasswordBox
            || element is Selector
            || element is CheckBox
            || element is RadioButton;
    }

    void ClearPreviousTargetWiring() {
        if (_wiredTarget == null) return;
        if (_label != null && AutomationProperties.GetLabeledBy(_wiredTarget) == _label) {
            AutomationProperties.SetLabeledBy(_wiredTarget, null);
        }
        if (_ownedHelpText) {
            AutomationProperties.SetHelpText(_wiredTarget, "");
            _ownedHelpText = false;
        }
        _wiredTarget = null;
    }

    void SyncField() {
        string labelText = LabelText ?? "";
        string helpText = HelpText ?? "";
        UIElement target = ResolvedTarget;

        if (_wiredTarget != null && _wiredTarget != target) {
            ClearPreviousTargetWiring();
        }

        if (_label != null) {
            _label.Foreground = LabelForeground ?? DefaultLabelBrush;
            _label.Visibility = String.IsNullOrWhiteSpace(labelText) ? Visibility.Collapsed : Visibility.Visible;
            _label.Content = new TextBlock {
                Text = labelText,
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetName(_label, labelText);
            _label.Target = target;
        }

        if (_help != null) {
            _help.Foreground = HelpForeground ?? DefaultHelpBrush;
            _help.Text = helpText;
            _help.Visibility = String.IsNullOrWhiteSpace(helpText) ? Visibility.Collapsed : Visibility.Visible;
        }

        if (target != null) {
            if (_label != null) {
                AutomationProperties.SetLabeledBy(target, _label);
            }
            if (!String.IsNullOrWhiteSpace(helpText)) {
                AutomationProperties.SetHelpText(target, helpText);
                _ownedHelpText = true;
            } else if (_ownedHelpText) {
                AutomationProperties.SetHelpText(target, "");
                _ownedHelpText = false;
            }
            _wiredTarget = target;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() {
        return new LabeledFieldAutomationPeer(this);
    }
}

public class LabeledFieldAutomationPeer : FrameworkElementAutomationPeer {
    public LabeledFieldAutomationPeer(LabeledField owner) : base(owner) { }

    protected override bool IsControlElementCore() {
        return false;
    }

    protected override bool IsContentElementCore() {
        return false;
    }
}

public static class AccessibleControls {
    public static bool ContainsPrivateUseGlyph(string text) {
        if (String.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++) {
            char c = text[i];
            if (c >= '\uE000' && c <= '\uF8FF') return true;
        }
        return false;
    }

    public static void VerifyAccessibility(DependencyObject root) {
        if (root == null) throw new ArgumentNullException("root");
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0) {
            var current = stack.Pop();
            var fe = current as FrameworkElement;
            if (fe != null && !fe.IsVisible) continue;

            var labeled = current as LabeledField;
            if (labeled != null) {
                if (labeled.IsTabStop) throw new Exception("LabeledField must not be a tab stop: " + labeled.LabelText);
                var fieldPeer = UIElementAutomationPeer.CreatePeerForElement(labeled);
                if (fieldPeer == null || fieldPeer.IsControlElement() || fieldPeer.IsContentElement()) {
                    throw new Exception("LabeledField peer must be transparent: " + labeled.LabelText);
                }
                var target = labeled.ResolvedTarget;
                if (target == null) throw new Exception("LabeledField missing target: " + labeled.LabelText);
                var labeledBy = AutomationProperties.GetLabeledBy(target) as Label;
                if (labeledBy == null || labeledBy.Target != target) {
                    throw new Exception("LabeledField missing LabeledBy/Target link: " + labeled.LabelText);
                }
            }

            if (fe != null && fe.TemplatedParent == null && IsAuditedInteractiveControl(fe)) {
                var peer = UIElementAutomationPeer.CreatePeerForElement(fe);
                if (peer == null) throw new Exception("Missing AutomationPeer for " + fe.GetType().Name + " " + fe.Name);
                string name = peer.GetName();
                if (String.IsNullOrWhiteSpace(name)) {
                    throw new Exception("Unnamed interactive control: " + fe.GetType().Name + " (" + fe.Name + ")");
                }
                if (ContainsPrivateUseGlyph(name)) {
                    throw new Exception("Control UIA name contains Private Use Area glyph: " + fe.GetType().Name + " (" + fe.Name + ")");
                }
                var iconBtn = fe as IconButton;
                if (iconBtn != null) {
                    if (!(peer is IconButtonAutomationPeer)) {
                        throw new Exception("IconButton must use IconButtonAutomationPeer: " + iconBtn.Name);
                    }
                    string tip = iconBtn.ToolTip as string;
                    if (!String.IsNullOrWhiteSpace(tip) &&
                        String.Equals(tip.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                        !String.IsNullOrEmpty(peer.GetHelpText())) {
                        throw new Exception("IconButton duplicated HelpText for matching ToolTip: " + iconBtn.Name);
                    }
                }
            }

            int count = VisualTreeHelper.GetChildrenCount(current);
            for (int i = 0; i < count; i++) {
                stack.Push(VisualTreeHelper.GetChild(current, i));
            }
        }
    }

    static bool IsAuditedInteractiveControl(FrameworkElement fe) {
        return fe is Button
            || fe is TextBox
            || fe is PasswordBox
            || fe is ComboBox
            || fe is CheckBox
            || fe is RadioButton;
    }

    public static void RunSelfTests() {
        var dupIcon = new IconButton {
            Glyph = "\uE921",
            AccessibleName = "Minimize",
            ToolTip = "Minimize"
        };
        var dupPeer = UIElementAutomationPeer.CreatePeerForElement(dupIcon);
        if (!(dupPeer is IconButtonAutomationPeer)) throw new Exception("IconButton peer type mismatch");
        if (dupPeer.GetName() != "Minimize") throw new Exception("IconButton GetName failed");
        if (ContainsPrivateUseGlyph(dupPeer.GetName())) throw new Exception("IconButton exposed PUA glyph");
        if (dupPeer.GetHelpText() != "") throw new Exception("IconButton failed to suppress duplicate HelpText");

        var richIcon = new IconButton {
            Glyph = "\uE8BB",
            AccessibleName = "Hide to tray",
            ToolTip = "Hide to tray (Ctrl+Q or Shift+Click to quit)"
        };
        var richPeer = UIElementAutomationPeer.CreatePeerForElement(richIcon);
        if (richPeer.GetName() != "Hide to tray") throw new Exception("IconButton custom name failed");
        if (richPeer.GetHelpText() != "Hide to tray (Ctrl+Q or Shift+Click to quit)") {
            throw new Exception("IconButton dropped distinct HelpText");
        }

        var fallbackIcon = new IconButton { Name = "FallbackBtn", Glyph = "\uE710" };
        var fallbackPeer = UIElementAutomationPeer.CreatePeerForElement(fallbackIcon);
        string fallbackName = fallbackPeer.GetName();
        if (String.IsNullOrWhiteSpace(fallbackName) || ContainsPrivateUseGlyph(fallbackName)) {
            throw new Exception("IconButton fallback exposed empty or PUA name");
        }

        var input = new TextBox();
        var field = new LabeledField {
            LabelText = "Model ID",
            HelpText = "Enter provider model identifier",
            TargetElement = input,
            Content = input
        };
        field.ApplyTemplate();
        if (field.IsTabStop) throw new Exception("LabeledField must have IsTabStop=false");
        var fieldPeer = UIElementAutomationPeer.CreatePeerForElement(field);
        if (fieldPeer == null || fieldPeer.IsControlElement() || fieldPeer.IsContentElement()) {
            throw new Exception("LabeledField peer must be transparent");
        }
        var label = AutomationProperties.GetLabeledBy(input) as Label;
        if (label == null || label.Target != input) throw new Exception("LabeledField LabeledBy/Target link failed");
        if (AutomationProperties.GetName(label) != "Model ID") throw new Exception("LabeledField label name mismatch");
        if (AutomationProperties.GetHelpText(input) != "Enter provider model identifier") {
            throw new Exception("LabeledField HelpText link failed");
        }
    }
}
}
