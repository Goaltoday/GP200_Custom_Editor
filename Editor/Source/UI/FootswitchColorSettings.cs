using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gp200.Replica;

public sealed partial class SettingsWindow
{
    FootswitchColors? ledColors;
    byte[]? ledDraft;
    string? ledNotice;
    Button? applyLeds,revertLeds;
    bool LedDirty=>ledColors!=null && ledDraft!=null && !ledColors.Pairs.SequenceEqual(ledDraft);

    bool DiscardLedChanges()
    {
        if(!LedDirty)return true;
        if(UiDialogs.Show(this,SceneText("Discard the LED color changes you haven't applied?",
            "¿Descartar los cambios de colores LED sin aplicar?"),SceneText("LED colors","Colores LED"),
            MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
        ledDraft=null;
        return true;
    }

    async Task ReadLedColors()
    {
        // Keep a pending draft across assignment edits and template changes.
        // Apply checks the original device revision again before any write.
        if(LedDirty)return;
        ledColors=null;ledDraft=null;ledNotice=null;
        if(sceneFsTable is not {Status:0,Actions.Length:22} || !Mx42SceneUsb.Universal)return;
        try
        {
            var c=await FootswitchColors.ReadAsync();
            if(c==null)return; // assignment-only SFU2
            if(c.Status==0){ledColors=c;ledDraft=c.Pairs.ToArray();return;}
            ledNotice=SceneText("LED colors unavailable. Close LED Colors on the pedal and read again.",
                "Colores no disponibles. Cierra LED Colors en la pedalera y vuelve a leerla.");
        }
        catch(Exception ex) when(ex is IOException or TimeoutException or InvalidDataException)
        {
            ledNotice=SceneText("LED colors could not be read. ","No se pudieron leer los colores LED. ")+ex.Message;
        }
    }

    static readonly string[] LedEn=["Default","Off","Red","Green","Yellow","Blue","Magenta","Cyan","White","Auto"];
    static readonly string[] LedEs=["Por defecto","Apagado","Rojo","Verde","Amarillo","Azul","Magenta","Cian","Blanco","Auto"];
    static readonly uint[] LedRgb=[0,0x080b10,0xff8077,0x57dbb6,0xffd568,0x75b9ff,0xe79be9,0x67dcec,0xe4ebf5,0];
    sealed record Swatch(string Name,Brush Fill,Brush Edge);
    static readonly DataTemplate LedTemplate=(DataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <StackPanel Orientation="Horizontal">
            <Border Width="11" Height="11" CornerRadius="6" Margin="0,0,6,0" BorderThickness="1"
                    BorderBrush="{Binding Edge}" Background="{Binding Fill}" />
            <TextBlock Text="{Binding Name}" />
          </StackPanel>
        </DataTemplate>
        """);
    static ComboBoxItem LedOption(int color)
    {
        string label=SceneText(LedEn[color],LedEs[color]);
        uint rgb=LedRgb[color];
        var fill=rgb==0?Brushes.Transparent:new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        var swatch=new Swatch(label,fill,rgb==0 || color==1?Brushes.SlateGray:Brushes.Transparent);
        var item=new ComboBoxItem{Content=swatch,ContentTemplate=LedTemplate,IsEnabled=color!=9};
        TextSearch.SetText(item,label);
        System.Windows.Automation.AutomationProperties.SetName(item,label);
        return item;
    }

    void AddLedPickers(StackPanel card,int index)
    {
        if(ledDraft==null)return;
        void Picker(string label,int shift)
        {
            var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
            row.Children.Add(new TextBlock{Text=label,Width=40,VerticalAlignment=VerticalAlignment.Center});
            int initial=(ledDraft[index]>>shift)&15;
            var combo=new ComboBox{Tag=$"led-{index}-{label}"};
            System.Windows.Automation.AutomationProperties.SetName(combo,$"FS{index+1} LED {label}");
            for(int i=0;i<=(initial==9?9:8);i++)combo.Items.Add(LedOption(i));
            combo.SelectedIndex=initial;
            combo.SelectionChanged+=(_,_)=>
            {
                int value=combo.SelectedIndex;
                if(ledDraft==null||value is <0 or >8)return;
                ledDraft[index]=(byte)((ledDraft[index]&~(15<<shift))|(value<<shift));
                if(applyLeds!=null && revertLeds!=null)applyLeds.IsEnabled=revertLeds.IsEnabled=LedDirty;
            };
            row.Children.Add(combo);card.Children.Add(row);
        }
        Picker("ON",0);Picker("OFF",4);
    }

    void AddLedActions(StackPanel panel)
    {
        if(ledNotice!=null)panel.Children.Add(new TextBlock{Text=ledNotice,TextWrapping=TextWrapping.Wrap,Margin=new(0,4,0,10)});
        if(ledColors==null||ledDraft==null)return;
        var bar=new WrapPanel{Margin=new(0,0,0,12)};
        bar.Children.Add(new TextBlock{Text=SceneText("LED colors · Shared across all modes","Colores LED · Comunes a todos los modos"),
            VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,16,0)});
        applyLeds=new Button{Tag="led-apply",Content=SceneText("Apply colors","Aplicar colores"),Padding=new(10,4,10,4),IsEnabled=LedDirty};
        revertLeds=new Button{Tag="led-revert",Content=SceneText("Revert","Revertir"),Margin=new(8,0,0,0),Padding=new(10,4,10,4),IsEnabled=LedDirty};
        var defaults=new Button{Tag="led-defaults",Content=SceneText("Reset to default","Restablecer colores"),Margin=new(8,0,0,0),Padding=new(10,4,10,4)};
        bar.Children.Add(applyLeds);bar.Children.Add(revertLeds);bar.Children.Add(defaults);panel.Children.Add(bar);
        revertLeds.Click+=(_,_)=>{ledDraft=ledColors.Pairs.ToArray();Render();};
        applyLeds.Click+=async(_,_)=>await SaveColors(false);
        defaults.Click+=async(_,_)=>await SaveColors(true);
        Task SaveColors(bool reset)=>Work(async()=>
        {
            if(reset && UiDialogs.Show(this,SceneText(
                "Restore and save the default ON and OFF colors for FS1–FS8 in all modes? Unapplied color changes will be discarded.",
                "¿Restablecer y guardar los colores ON y OFF de FS1–FS8 para todos los modos? Se descartarán los cambios de color sin aplicar."),
                SceneText("LED colors","Colores LED"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)
                return SceneText("Colors unchanged.","Colores sin cambios.");
            try
            {
                ledColors=await FootswitchColors.ApplyAsync(ledColors,reset?new byte[FootswitchColors.Count]:ledDraft);
                ledDraft=ledColors.Pairs.ToArray();Render();
                return SceneText("LED colors saved and verified.","Colores LED guardados y verificados.");
            }
            catch(Exception ex)
            {
                // A failed acknowledgement may follow a completed write. No automatic retry.
                ledColors=null;ledDraft=null;
                ledNotice=SceneText("Read the pedal again before editing LED colors.","Vuelve a leer la pedalera antes de editar los colores LED.");
                Render();return ex.Message;
            }
        });
    }
}
