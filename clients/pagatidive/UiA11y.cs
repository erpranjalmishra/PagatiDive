using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace PagatiDive {
internal static class UiA11y {
    internal static void NameControl(DependencyObject control,string name,string helpText=null){
        if(control==null)return;
        if(!String.IsNullOrWhiteSpace(name))AutomationProperties.SetName(control,name.Trim());
        if(!String.IsNullOrWhiteSpace(helpText))AutomationProperties.SetHelpText(control,helpText.Trim());
    }

    internal static Label AddLabeledField(Panel container,ResourceDictionary resources,string labelText,UIElement input,string helpText=null,Brush foreground=null,double fontSize=0,Thickness? labelMargin=null){
        if(container==null)throw new ArgumentNullException("container");
        if(input==null)throw new ArgumentNullException("input");
        var label=new Label{Content=labelText??"",Target=input};
        if(resources!=null&&resources.Contains("FieldLabel")&&resources["FieldLabel"] is Style){
            label.Style=(Style)resources["FieldLabel"];
        }else{
            label.Padding=new Thickness(0);
            label.FontWeight=FontWeights.SemiBold;
            label.FontSize=12;
        }
        if(foreground!=null)label.Foreground=foreground;
        if(fontSize>0)label.FontSize=fontSize;
        if(labelMargin.HasValue)label.Margin=labelMargin.Value;
        AutomationProperties.SetLabeledBy(input,label);
        if(!String.IsNullOrWhiteSpace(helpText))AutomationProperties.SetHelpText(input,helpText.Trim());
        container.Children.Add(label);
        container.Children.Add(input);
        return label;
    }

    internal static bool ContainsPrivateUse(string text){
        if(String.IsNullOrEmpty(text))return false;
        for(int i=0;i<text.Length;i++){
            char c=text[i];
            if(c>='\uE000'&&c<='\uF8FF')return true;
        }
        return false;
    }

    internal static void VerifyBuilderSelfTest(ResourceDictionary resources){
        var panel=new StackPanel();
        var tb=new TextBox();
        var pb=new PasswordBox();
        var cb=new ComboBox();
        var l1=AddLabeledField(panel,resources,"_Test text",tb,"Text helper");
        var l2=AddLabeledField(panel,resources,"_Test secret",pb,"Secret helper");
        var l3=AddLabeledField(panel,resources,"_Test choice",cb,"Choice helper");
        if(l1.Target!=tb||AutomationProperties.GetLabeledBy(tb)!=l1||AutomationProperties.GetHelpText(tb)!="Text helper")
            throw new Exception("UiA11y TextBox field builder check failed");
        if(l2.Target!=pb||AutomationProperties.GetLabeledBy(pb)!=l2||AutomationProperties.GetHelpText(pb)!="Secret helper")
            throw new Exception("UiA11y PasswordBox field builder check failed");
        if(l3.Target!=cb||AutomationProperties.GetLabeledBy(cb)!=l3||AutomationProperties.GetHelpText(cb)!="Choice helper")
            throw new Exception("UiA11y ComboBox field builder check failed");
        if(panel.Children.Count!=6)throw new Exception("UiA11y builder child count mismatch");
        var compact=new TextBox();
        NameControl(compact,"Compact field","Compact helper");
        if(AutomationProperties.GetName(compact)!="Compact field"||AutomationProperties.GetHelpText(compact)!="Compact helper")
            throw new Exception("UiA11y NameControl check failed");
        if(!ContainsPrivateUse("\uE713")||ContainsPrivateUse("Settings"))
            throw new Exception("UiA11y PUA detection check failed");
    }

    // Keep UI Automation client calls on an MTA worker thread.
    internal static void VerifyWindowAutomation(IntPtr hwnd,string viewName,string[] requiredLabeledIds){
        if(hwnd==IntPtr.Zero)throw new Exception("Missing window handle for UIA check ("+viewName+")");
        AutomationElement root=AutomationElement.FromHandle(hwnd);
        if(root==null)throw new Exception("Missing UIA root for "+viewName);
        var controlTypes=new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ComboBox)
        );
        var filter=new AndCondition(
            new PropertyCondition(AutomationElement.IsOffscreenProperty,false),
            new PropertyCondition(AutomationElement.IsKeyboardFocusableProperty,true),
            controlTypes
        );
        var controls=root.FindAll(TreeScope.Descendants,filter);
        if(controls==null||controls.Count==0)throw new Exception("No focusable UIA controls found in "+viewName);
        var labeledFound=new HashSet<string>(StringComparer.Ordinal);
        foreach(AutomationElement el in controls){
            string id=el.Current.AutomationId??"";
            string name=(el.Current.Name??"").Trim();
            string typeName=el.Current.ControlType!=null?el.Current.ControlType.ProgrammaticName:"Unknown";
            if(String.IsNullOrEmpty(name))
                throw new Exception("Missing accessible Name in "+viewName+" for "+typeName+" ("+id+")");
            if(ContainsPrivateUse(name))
                throw new Exception("Private Use Area glyph in accessible Name in "+viewName+" for "+id+": "+name);
            if(requiredLabeledIds!=null&&id.Length>0){
                for(int i=0;i<requiredLabeledIds.Length;i++){
                    if(String.Equals(id,requiredLabeledIds[i],StringComparison.Ordinal)){
                        if(el.Current.LabeledBy==null)
                            throw new Exception("Missing UIA LabeledBy in "+viewName+" for "+id);
                        labeledFound.Add(id);
                    }
                }
            }
        }
        if(requiredLabeledIds!=null){
            for(int i=0;i<requiredLabeledIds.Length;i++){
                if(!labeledFound.Contains(requiredLabeledIds[i]))
                    throw new Exception("Expected labeled control not found in "+viewName+": "+requiredLabeledIds[i]);
            }
        }
    }
}
}
