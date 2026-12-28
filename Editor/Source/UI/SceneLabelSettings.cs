using System.Windows;
using System.Windows.Controls;

namespace Gp200.Replica;

internal sealed partial class SceneToolbar
{
    internal readonly StackPanel NameRow=new(){Orientation=Orientation.Horizontal,Width=218,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock nameTitle=new(){VerticalAlignment=VerticalAlignment.Center,Width=76};
    readonly ComboBox nameChoice=new(){Tag="scene-name",Width=140,ItemsSource=SceneLabels.Words};
    internal Func<SceneLabels,int,byte,Task<SceneLabels>>? Rename;
    SceneLabels? labels;
    int nameIndex=-1;
    bool syncingName;

    void BuildNameRow()
    {
        NameRow.Children.Add(nameTitle);
        NameRow.Children.Add(nameChoice);
        nameChoice.ToolTip=L("Rename the active Scene. Save the preset to keep the name.","Renombra la escena activa. Guarda el preset para conservar el nombre.");
        nameChoice.SelectionChanged+=async(_,_)=>{
            if(syncingName||!nameChoice.IsEnabled||labels is not {} source||Rename==null||nameIndex<0||nameChoice.SelectedIndex<0)return;
            int index=nameIndex;
            byte id=(byte)nameChoice.SelectedIndex;
            if(id==source.Ids[index])return;
            busy=true;Refresh();
            try{Names(await Rename(source,index,id));}
            catch(Exception e){Names(null);Failed?.Invoke(e);}
            finally{busy=false;Refresh();}
        };
    }

    void RefreshName()
    {
        bool show=connected&&SceneLabels.Supported&&Choices.Visibility==Visibility.Visible;
        NameRow.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        int index=Status switch{0 or 1 or 2 or 3=>Status.Value,6 or 7 or 8 or 9=>Status.Value-2,_=>-1};
        if(!show||labels==null||index>=labels.Count)index=-1;
        syncingName=true;
        try{
            if(index!=nameIndex)nameChoice.IsDropDownOpen=false;
            nameIndex=index;
            nameTitle.Text=index<0?(Status==5?"BASE":L("Scene","Escena")):L("Scene ","Escena ")+(char)('A'+index);
            nameChoice.IsEnabled=index>=0&&Toggle.IsEnabled;
            if(!busy)nameChoice.SelectedIndex=index<0?-1:labels!.Ids[index];
        }
        finally{syncingName=false;}
    }
}

public sealed partial class EditorWindow
{
    async Task<SceneLabels> RenameActiveScene(SceneLabels source,int index,byte id)
    {
        var entry=liveEntry;var session=live;
        if(session==null||entry==null||entry!=current||entry.DeviceSlot!=source.Slot||liveBusy||livePump||pendingLive!=null||loadingLibrary||devicePanelOpen||sliderGesture||chainGesture)
            throw new InvalidOperationException(UiText.T("Espera a que termine la edición pendiente."));
        liveBusy=true;IsEnabled=false;
        try{
            while(polling||sceneStatusPolling)await Task.Delay(15);
            await DeviceMidi.OperationGate.WaitAsync();
            try{
                if(live!=session||entry!=liveEntry||entry!=current||entry.DeviceSlot!=source.Slot||
                   await SceneMailbox.Command(source.Slot,session.Baseline.GetEffect(10).Code,0,null,true)!=SceneMailbox.StatusFor(index))
                    throw new IOException("Active Scene changed. No name sent.");
                var ids=(byte[])source.Ids.Clone();
                ids[index]=id;
                var verified=await source.Set(ids);
                entry.MarkSceneCaptured();
                RefreshLibrary();
                status.Text=UiText.Language=="es"?"Nombre verificado en RAM. Pulsa SAVE para conservarlo.":"Name verified in RAM. Press SAVE to keep it.";
                return verified;
            }
            finally{DeviceMidi.OperationGate.Release();}
        }
        finally{nextSceneStatus=DateTime.MinValue;liveBusy=false;IsEnabled=true;}
    }
}
