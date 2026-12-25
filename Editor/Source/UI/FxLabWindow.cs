using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Gp200.Replica;

internal sealed class FxLabWindow:Window
{
    readonly ListBox list=new(){MinHeight=140,BorderThickness=new(0)};
    readonly TextBox filter=new(){MinWidth=160,VerticalContentAlignment=VerticalAlignment.Center};
    readonly CheckBox compatible=new(){IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock file=new(){FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
    readonly TextBlock details=new(){FontSize=12,Margin=new(0,4,0,0)};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock count=new(){VerticalAlignment=VerticalAlignment.Center,Margin=new(12,0,0,0)};
    readonly ProgressBar progress=new(){Height=4,Margin=new(0,12,0,12),Visibility=Visibility.Hidden};
    readonly Button browse=new(),refresh=new(),load=new();
    IReadOnlyList<FxDestination> targets=[];
    FxPackage? package;
    bool busy;
    static string T(string en,string es)=>UiText.Language=="es"?es:en;
    static SolidColorBrush ColorOf(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
    static readonly Brush accent=ColorOf("#70E0BA"),muted=ColorOf("#A1B3C5"),warning=ColorOf("#FFBF80");

    internal FxLabWindow(bool readOnOpen=true)
    {
        EditorWindow.StyleDialog(this);
        Title="Load FX Lab";
        Width=780;MinWidth=660;Height=646;MinHeight=520;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel{Margin=new(20)};
        Content=panel;
        void Docked(FrameworkElement child,Dock side){DockPanel.SetDock(child,side);panel.Children.Add(child);}
        var top=new StackPanel();
        Docked(top,Dock.Top);
        var title=new DockPanel{Margin=new(0,0,0,14)};
        refresh.Content=T("Refresh","Actualizar");
        DockPanel.SetDock(refresh,Dock.Right);title.Children.Add(refresh);
        title.Children.Add(new TextBlock{Text="FX Lab",FontSize=23,FontWeight=FontWeights.Bold,VerticalAlignment=VerticalAlignment.Center});
        top.Children.Add(title);
        browse.Content=T("Browse…","Examinar…");
        var packageRow=new DockPanel();
        DockPanel.SetDock(browse,Dock.Right);packageRow.Children.Add(browse);
        file.Text=T("Choose a .fxlab file","Elige un archivo .fxlab");
        details.Text=T("Only install packages from sources you trust.","Instala solo paquetes de fuentes de confianza.");
        details.Foreground=muted;
        var labels=new StackPanel{Margin=new(0,0,8,0)};
        labels.Children.Add(file);labels.Children.Add(details);packageRow.Children.Add(labels);
        top.Children.Add(new Border{Background=ColorOf("#192634"),Padding=new(14),CornerRadius=new(8),Child=packageRow});
        var tools=new DockPanel{Margin=new(0,14,0,12)};
        compatible.Content=T("Available only","Solo disponibles");
        compatible.Style=(Style)FindResource("ChainToggle");
        compatible.Margin=new(14,0,0,0);
        compatible.Foreground=Foreground;
        DockPanel.SetDock(count,Dock.Right);tools.Children.Add(count);
        DockPanel.SetDock(compatible,Dock.Right);tools.Children.Add(compatible);
        tools.Children.Add(new TextBlock{Text=T("Search","Buscar"),Margin=new(0,0,12,0),VerticalAlignment=VerticalAlignment.Center});
        tools.Children.Add(filter);
        top.Children.Add(tools);
        var header=Row(T("Destination","Destino"),T("Installed","Instalado"),T("Capacity","Capacidad"),T("Status","Estado"),muted,true);
        header.Margin=new(9,0,26,6);top.Children.Add(header);
        var actions=new DockPanel();
        load.Content=T("Install effect","Instalar efecto");
        load.Background=ColorOf("#126C69");load.Padding=new(18,10,18,10);load.Margin=new(16,0,0,0);
        DockPanel.SetDock(load,Dock.Right);actions.Children.Add(load);actions.Children.Add(status);
        Docked(actions,Dock.Bottom);progress.Foreground=accent;Docked(progress,Dock.Bottom);
        list.Background=ColorOf("#15202C");list.Foreground=Foreground;
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        panel.Children.Add(list);
        filter.TextChanged+=(_,_)=>Fill();
        compatible.Click+=(_,_)=>Fill();
        list.SelectionChanged+=(_,_)=>Enable();
        refresh.Click+=async(_,_)=>await Refresh();
        browse.Click+=(_,_)=>Choose();
        load.Click+=async(_,_)=>await Install();
        Closing+=(_,e)=>e.Cancel=busy;
        Enable();
        if(readOnOpen)Loaded+=async(_,_)=>await Refresh();
    }

    static Grid Row(string destination,string installed,string capacity,string state,Brush color,bool header=false)
    {
        var grid=new Grid();
        foreach(var width in new[]{new GridLength(1.35,GridUnitType.Star),new GridLength(1,GridUnitType.Star),new GridLength(94),new GridLength(102)})
            grid.ColumnDefinitions.Add(new(){Width=width});
        foreach(string value in new[]{destination,installed,capacity,state})
        {
            int index=grid.Children.Count;
            var text=new TextBlock{Text=value,FontSize=header?11:12,Margin=new(0,2,6,2),TextTrimming=TextTrimming.CharacterEllipsis,
                ToolTip=value,FontWeight=header?FontWeights.SemiBold:FontWeights.Normal};
            if(header||index==2)text.Foreground=muted;
            else if(index==3)text.Foreground=color;
            Grid.SetColumn(text,index);grid.Children.Add(text);
        }
        return grid;
    }
    void Message(string text,bool error=false){status.Foreground=error?warning:accent;status.Text=text;}
    void Enable()
    {
        browse.IsEnabled=refresh.IsEnabled=filter.IsEnabled=list.IsEnabled=compatible.IsEnabled=!busy;
        load.IsEnabled=!busy&&package!=null&&list.SelectedItem is ListBoxItem{IsEnabled:true,Tag:FxDestination};
    }
    void Fill()
    {
        list.Items.Clear();
        foreach(var t in targets)
        {
            if(!(t.Label+" "+t.CurrentName).Contains(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase))continue;
            bool fits=package==null||t.Fits(package);
            bool same=package!=null&&t.CurrentId==FxInventory.DirectId(t.Key,package.Revision);
            bool available=fits&&!t.Disabled&&!t.InUse&&!same;
            if(compatible.IsChecked==true&&!available)continue;
            string state=t.Disabled?T("Unavailable","Bloqueado"):t.InUse?T("In use","En uso"):same?T("Installed","Instalado"):
                !fits?T("Too small","Sin espacio"):t.CurrentId!=null?T("Replace","Reemplazar"):T("Available","Disponible");
            list.Items.Add(new ListBoxItem{Tag=t,IsEnabled=available,Opacity=available?1:0.68,
                Content=Row(t.Label,t.CurrentName??(t.Disabled?"—":"Stock"),$"{t.Capacity:N0} B",state,
                    available&&t.CurrentId==null?accent:warning)});
        }
        count.Text=$"{list.Items.Count} / {targets.Count}";count.Foreground=muted;
        Enable();
    }
    void Choose()
    {
        var picker=new OpenFileDialog{Filter="FX Lab|*.fxlab",CheckFileExists=true};
        if(picker.ShowDialog(this)!=true)return;
        package=null;
        try
        {
            package=FxPackage.Open(picker.FileName);
            file.Text=package.Name+"   ·   "+picker.SafeFileName;file.ToolTip=picker.SafeFileName;
            details.Text=T($"Required capacity   {package.Stored:N0} B",$"Capacidad necesaria   {package.Stored:N0} B");
            Message(targets.Count==0?T("Refresh to read the pedal.","Actualiza para leer la pedalera."):
                T("Select a destination. Replacements affect all presets.","Elige un destino. El cambio afecta a todos los presets."));
        }
        catch(Exception ex){file.Text=picker.SafeFileName;file.ToolTip=null;details.Text="";Message(ex.Message,true);}
        Fill();
    }
    async Task Refresh(string? success=null)
    {
        busy=true;targets=[];Fill();
        Message(T("Reading the pedal…","Leyendo la pedalera…"));
        try
        {
            targets=await FxLabService.Read();
            Message(success??T("The active preset reserves its effects even in bypass.","El preset activo reserva sus efectos también en bypass."));
        }
        catch(Exception ex){Message((success==null?"":success+" ")+ex.Message,true);}
        finally{busy=false;Fill();}
    }
    async Task Install()
    {
        if(busy||package==null||list.SelectedItem is not ListBoxItem{IsEnabled:true,Tag:FxDestination target})return;
        var source=package;
        string effects=$"{target.Label}\n{target.CurrentName??"Stock"}   →   {source.Name}\n\n";
        string confirm=T("This replaces the effect globally. Presets and scenes using the old effect may stop loading correctly. A power loss can destroy the replacement. Keep the pedal connected and idle. Install?",
            "El cambio es global. Los presets y escenas que usen el efecto anterior podrían dejar de cargarse correctamente. Un corte de corriente puede perder el efecto. Mantén la pedalera conectada y en reposo. ¿Instalar?");
        if(MessageBox.Show(this,effects+confirm,Title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        busy=true;Enable();progress.Value=0;progress.Maximum=source.Length;progress.Visibility=Visibility.Visible;
        Message(T("Rechecking the destination…","Verificando el destino…"));
        try
        {
            await FxLabService.Install(source,target,at=>
            {
                progress.Value=at;
                Message(at==source.Length?T("Validating, saving and verifying…","Validando, guardando y verificando…"):
                    T($"Transferring {at*100/source.Length}%",$"Transfiriendo {at*100/source.Length}%"));
            });
            await Refresh(T($"{source.Name} installed and verified at {target.Key:000}.",$"{source.Name} instalado y verificado en {target.Key:000}."));
        }
        catch(Exception ex){targets=[];Fill();Message(ex.Message,true);}
        finally{busy=false;progress.Visibility=Visibility.Hidden;Enable();}
    }
}
