using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Gp200.Replica;
internal static class SceneFootswitch
{
    internal static bool Supported=>CatalogRuntime.Current.IsMx42;
    internal static int Template(int stock,int? sceneStatus)=>sceneStatus is >=0 and <=3 or 5 or >=6 and <=9?3:stock is >=0 and <=2?stock:-1;
    internal static readonly string[] SceneActions=[..DeviceSettings.Actions,"Scene A","Scene B","Scene C","Scene D","Capture"];
}
public sealed partial class SettingsWindow
{
    static string SceneText(string en,string es)=>UiText.Language=="es"?es:en;
    int? footswitchSceneStatus;
    SceneFsTable? sceneFsTable;
    string? sceneFsError;
    bool HasSceneFootswitchControl=>SceneFootswitch.Supported||sceneFsTable?.Status is 0 or 1;
    async Task ReadSettings()
    {
        state=await DeviceSettings.ReadAsync();
        if(Mx42SceneUsb.Universal&&state.Global(40)==3)DeviceSession.Current.PlayViewObserved=true;
        footswitchSceneStatus=null;sceneFsTable=null;sceneFsError=null;
        // Probe the device directly, including with a clean Stock/default local
        // profile. A validated Scene FS reply is the capability; no JSON is required.
        try{if(!CatalogRuntime.Current.IsMx42)throw new NotSupportedException("Scenes require MX42.");sceneFsTable=await SceneFootswitchProtocol.ReadAsync();if(sceneFsTable.Status!=0)sceneFsError="Scene FS configuration is not ready. Read again.";}
        catch(Exception e){sceneFsError=e.Message;}
        await ReadLedColors();
        if(HasSceneFootswitchControl)
        {
            try{var active=await new BankService().ActiveAsync();footswitchSceneStatus=await SceneMailbox.Command(active.Index,active.GetEffect(10).Code,0,null);}
            catch{footswitchSceneStatus=null;}
        }
        editingTemplate=SceneFootswitch.Template(state.Global(24),footswitchSceneStatus);
    }
    void BuildFootswitchPanel()
    {
        var fs=Tab("Footswitch");var controls=new WrapPanel{Margin=new Thickness(0,0,0,10)};fs.Children.Add(controls);
        var mode=new StackPanel{Width=190};Choice(mode,SceneText("FS Mode","Modo FS"),["Wait","Initial"],state!.Global(35),0,v=>DeviceSettings.SetGlobal(35,v),60);controls.Children.Add(mode);
        controls.Children.Add(new TextBlock{Text=SceneText("Template","Plantilla"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,8,0)});
        var labels=new List<string>{"Patch Mode","Stomp Mode","User Mode"};if(HasSceneFootswitchControl)labels.Add("Scenes");
        var template=new ComboBox{Tag="footswitch-template",ItemsSource=labels.Select(UiText.T).ToArray(),SelectedIndex=Math.Min(editingTemplate,labels.Count-1),Width=150};controls.Children.Add(template);
        template.SelectionChanged+=async(_,_)=>
        {
            int selected=template.SelectedIndex;if(selected<0||selected==editingTemplate)return;
            await Work(async()=>
            {
                if(CatalogRuntime.Current.IsMx42||HasSceneFootswitchControl)
                {
                    if(!HasSceneFootswitchControl)throw new NotSupportedException("Custom Scene mode is not verified for this generation.");
                    var active=await new BankService().ActiveAsync();int actual=await SceneMailbox.Command(active.Index,active.GetEffect(10).Code,selected==3?2:1,null);
                    if(selected==3&&actual==4||selected!=3&&actual!=4)throw new IOException("Scene mode change was not confirmed.");
                }
                if(selected<3)state=await DeviceSettings.ApplyAsync(DeviceSettings.SetGlobal(24,selected));
                await ReadSettings();if(editingTemplate!=selected)throw new IOException("Footswitch template readback differs from the requested mode.");Render();return SceneText("Footswitch mode confirmed.","Modo Footswitch confirmado.");
            });
        };
        if(editingTemplate<0)
        {fs.Children.Add(new TextBlock{Text=SceneText("Unknown footswitch mode preserved. Read the device again before editing assignments.","Modo Footswitch desconocido conservado. Relee el equipo antes de editar asignaciones."),TextWrapping=TextWrapping.Wrap});return;}
        if(editingTemplate==3)
        {
            fs.Children.Add(new TextBlock{Text=sceneFsTable?.Status==0?SceneText("Scene FS · Assignments read from GP-200. Changes use its global settings persistence. Capture: hold this switch while selecting a Scene.","Scene FS · Asignaciones leídas de GP-200. Se usa su persistencia de ajustes globales. Capture: mantén pulsado mientras eliges una escena."):SceneText("Scene assignments require firmware with Scene FS USB support. Use Read GP-200 after installing it. ","Las asignaciones requieren firmware con soporte USB Scene FS. Pulsa Leer GP-200 después de instalarlo. ")+sceneFsError,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10),MaxWidth=700});
        }
        else
        {
            var reset=new Button{Content=UiText.T("Reset template…"),Padding=new Thickness(8,4,8,4),Margin=new Thickness(10,0,0,0)};controls.Children.Add(reset);
            reset.Click+=async(_,_)=>
            {
                int selected=editingTemplate;if(UiDialogs.Show(this,UiText.T($"¿Restablecer las asignaciones de {labels[selected]}? Se guardará una copia previa en Backups."),UiText.T("Reset footswitch template"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                await Work(async()=>{state=await DeviceSettings.ResetFootswitchAsync(selected);Render();return UiText.T("Solicitud de reset enviada; plantilla releída. Copia previa en Backups.");});
            };
        }
        var switches=new WrapPanel();fs.Children.Add(switches);
        AddLedActions(fs);
        bool wide=sceneFsTable?.Actions.Length==22;
        void AddScenePicker(StackPanel card,int index,string label,string tag)
        {
            var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
            row.Children.Add(new TextBlock{Text=label,Width=40,VerticalAlignment=VerticalAlignment.Center});
            var options=SceneFootswitch.SceneActions.Select((text,id)=>(id,text:UiText.T(text))).ToList();
            if(wide)
            {
                if(index>=16)options.RemoveAll(x=>x.id==31);
                for(int j=0;j<4;j++)options.Add((47+j,$"Scene {(char)('E'+j)}"));
                options.Add((35,"BASE"));
                for(int j=0;j<11;j++)options.Add((36+j,$"{j+1:00} "+SceneText("Block","Bloque")));
            }
            int value=sceneFsTable?.Status==0?sceneFsTable.Actions[index]:-1;
            var combo=new ComboBox{Tag=tag,IsEnabled=value>=0};
            foreach(var option in options)combo.Items.Add(option.text);
            if(wide&&value==63)
            {
                // Only display the existing binding. Choosing the same action explicitly is allowed.
                int id=index<20?state!.Footswitch(2,index):state!.Global(index==20?31:33);
                var source=index<20?SceneText("User","Usuario"):"EXT";
                var action=id>=0&&id<DeviceSettings.Actions.Length?UiText.T(DeviceSettings.Actions[id]):"—";
                combo.Items.Add(new ComboBoxItem{Content=$"{source} · {action}",IsEnabled=false});
                combo.SelectedIndex=options.Count;
                combo.ToolTip=SceneText("Current assignment from ","Asignación actual de ")+source+" · "+action;
            }
            else combo.SelectedIndex=options.FindIndex(x=>x.id==value);
            combo.SelectionChanged+=async(_,_)=>
            {
                int choice=combo.SelectedIndex;
                if(choice<0||choice>=options.Count||sceneFsTable==null||options[choice].id==value)return;
                await Work(async()=>{sceneFsTable=await SceneFootswitchProtocol.SetAsync(sceneFsTable,index,options[choice].id);Render();return SceneText("Assignment verified.","Asignación comprobada.");});
            };
            row.Children.Add(combo);card.Children.Add(row);
        }
        if(editingTemplate==3&&wide)
        {
            var extra=new WrapPanel();
            string[] names=["FS1 + FS5","FS5 + FS6","FS6 + FS7","FS7 + FS8","EXT 1","EXT 2"];
            for(int j=0;j<6;j++){
                var card=new StackPanel{Width=162,Margin=new Thickness(0,0,8,8)};
                card.Children.Add(new TextBlock{Text=names[j]});
                AddScenePicker(card,16+j,"TAP",$"scene-extra-{j}");extra.Children.Add(card);
            }
            fs.Children.Add(extra);
        }
        for(int i=0;i<8;i++)
        {
            int slot=i*2;var card=new StackPanel{Width=162,Margin=new Thickness(0,0,8,10)};
            card.Children.Add(new TextBlock{Text=$"FS {i+1}",FontSize=13,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,5)});
            if(editingTemplate==3)
            {
                foreach(string action in new[]{"TAP","HOLD"})
                {
                    AddScenePicker(card,slot+(action=="HOLD"?1:0),action,$"scene-assignment-{i}-{action}");

                }
            }
            else
            {
                Choice(card,"TAP",DeviceSettings.Actions,state!.Footswitch(editingTemplate,slot),0,a=>DeviceSettings.SetFootswitch(editingTemplate,slot,a),40);
                Choice(card,"HOLD",DeviceSettings.Actions,state!.Footswitch(editingTemplate,slot+1),0,a=>DeviceSettings.SetFootswitch(editingTemplate,slot+1,a),40);
            }
            AddLedPickers(card,i);
            switches.Children.Add(card);
        }
        if(editingTemplate!=3)
        {
            var combinations=new WrapPanel();fs.Children.Add(combinations);string[] names=["FS1 + FS5","FS5 + FS6","FS6 + FS7","FS7 + FS8"];
            for(int i=0;i<4;i++){int slot=16+i;var card=new StackPanel{Width=162,Margin=new Thickness(0,0,8,0)};card.Children.Add(new TextBlock{Text=names[i],Margin=new Thickness(0,0,0,4)});Choice(card,"TAP",DeviceSettings.Actions,state!.Footswitch(editingTemplate,slot),0,a=>DeviceSettings.SetFootswitch(editingTemplate,slot,a),40);combinations.Children.Add(card);}
        }
    }
}
