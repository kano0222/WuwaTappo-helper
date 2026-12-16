using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Tappo {
    // Offline fixtures only: no worker, app client, visible window, timer, tray or update check.
    internal static class ReadmePreview {
        public static void Render(string output) {
            Directory.CreateDirectory(output);
            var root=Path.Combine(Path.GetTempPath(),"tappo-readme-"+Guid.NewGuid().ToString("N"));
            var store=new RuntimeStore(root);
            const string appPath=@"C:\WuwaTappo\WuwaTappo.exe";
            var epoch=new DateTimeOffset(2026,10,27,12,0,0,TimeSpan.FromHours(8));
            var counts=new[]{1600,1600,1700,1800,1900,1905,1905,1905,1910,910,910,910,910};
            const int receiptFrame=9, confirmationFrame=11, confirmationDelay=58;
            const string operationId="preview-left-chest";
            var receiptTime=epoch.AddSeconds(receiptFrame);
            var receivedAt=receiptTime.ToUnixTimeMilliseconds();
            var rightTime=epoch.AddSeconds(-30);
            var rightReward=PreviewReward("preview-right",rightTime,"蓝色缎带","accessory","common");
            var leftReward=PreviewReward(operationId,receiptTime,"星星发夹","accessory","uncommon");
            try {
                RuntimeStore.AtomicWrite(Path.Combine(store.Root,"config.local.json"),new Settings {appPath=appPath});
                store.Write(AppearanceSettings.FileName,new AppearanceSettings {theme=AppearanceSettings.LilyTheme});
                var history=new ClaimHistory(store,appPath);
                history.Record(PreviewReward("preview-earlier-left",epoch.AddDays(-2),"秧秧 · 经典","character_skin","rare"),
                    rightReward);
                for(int frame=0;frame<counts.Length;frame++) {
                    var confirmed=frame>=confirmationFrame;
                    var time=epoch.AddSeconds(frame+(confirmed?confirmationDelay:0));
                    var now=time.ToUnixTimeMilliseconds();
                    var claimed=frame>=receiptFrame;
                    var confirming=claimed&&!confirmed;
                    if(confirming)store.Write("pending.json",new Journal {id=operationId,at=receiptTime.ToString("o"),
                        action=new Plan {kind="claim",side="left"},claimReceipt=leftReward});
                    else if(frame==confirmationFrame) {
                        history.Record(leftReward);
                        store.ClearPending();
                    }
                    var state=new Snapshot {time=now,loggedIn=true,available=counts[frame],
                        cumulative=counts[frame]+(claimed?12000:11000),consumed=claimed?12000:11000,
                        left=epoch.AddSeconds(receiptFrame+(claimed?1800:0)).ToUnixTimeMilliseconds(),right=rightTime.AddMinutes(30).ToUnixTimeMilliseconds(),
                        buttons=new Dictionary<string,bool>{{"left",false},{"right",false}}};
                    var status=new Status {at=time.ToString("o"),pid=Process.GetCurrentProcess().Id,running=true,connected=true,
                        paused=frame==6||frame==7||confirming,recovering=confirming,mode=Preference.UnifiedMode,state=state,claimsThisRun=confirmed?2:1,
                        chestTimes=new ChestTimes {updatedAt=now,left=state.left,right=state.right}};
                    store.Write("preferences.json",new Preference {mode=Preference.UnifiedMode});
                    var events=new List<string> {
                        Json.Encode(new {at=epoch.AddMinutes(-1).ToString("o"),@event="started"}),
                        Json.Encode(new {at=rightTime.ToString("o"),@event="claim-confirmed",side="right",operationId=rightReward.operationId,receivedAt=rightReward.receivedAt})
                    };
                    for(int i=2;i<=frame;i++) {
                        if(counts[i]>counts[i-1]) events.Add(Json.Encode(new {at=epoch.AddSeconds(i).ToString("o"),@event="boost-confirmed",delta=counts[i]-counts[i-1]}));
                    }
                    if(claimed) events.Add(Json.Encode(new {at=receiptTime.ToString("o"),@event="claim-received",side="left",operationId,receivedAt}));
                    if(confirmed) events.Add(Json.Encode(new {at=epoch.AddSeconds(confirmationFrame+confirmationDelay).ToString("o"),@event="claim-confirmed",side="left",operationId,receivedAt}));
                    File.WriteAllLines(store.FilePath("events.jsonl"),events);
                    using(var panel=new Panel(store,preview:true,managed:true)) {
                        panel.ReadClock=()=>now;panel.ReadStatus=()=>status;
                        panel.DispatchOverride=action=>{throw new InvalidOperationException("预览禁止执行自动化。");};
                        panel.SetPath(appPath);
                        panel.Render(Path.Combine(output,frame.ToString("000")+".png"));
                        if(panel.E<TextBlock>("ClaimsValue").Text!=(confirmed?"2":"1")||
                            panel.E<TextBlock>("TotalValue").Text!=(confirmed?"3":"2")||
                            panel.E<TextBlock>("StatusLabel").Text!=(confirming?"检查中":status.paused?"已暂停":"运行中"))
                            throw new InvalidOperationException("模拟状态渲染失败。");
                        var minWidth=(int)panel.Window.MinWidth;
                        var minHeight=(int)panel.Window.MinHeight;
                        if(frame==receiptFrame-1) {
                            // Alternate startup with an interrupted claim, before its receipt or confirmation.
                            var pending=new Journal {id=operationId,at=receiptTime.ToString("o"),
                                action=new Plan {kind="claim",side="left"},before=state};
                            store.Write("pending.json",pending);
                            var restart=epoch.AddSeconds(receiptFrame+5);
                            File.AppendAllText(store.FilePath("events.jsonl"),Json.Encode(new {at=restart.ToString("o"),@event="started"})+Environment.NewLine);
                            panel.ReadClock=()=>restart.ToUnixTimeMilliseconds();
                            panel.ReadStatus=()=>new Status {running=true,connected=true,paused=true,pid=status.pid,
                                at=restart.ToString("o"),fault=Worker.PendingMessage(pending)};
                            panel.Render(Path.Combine(output,"overview-confirmation.png"),minWidth,minHeight);
                            if(panel.E<Button>("ResetPendingButton").Visibility!=Visibility.Visible)
                                throw new InvalidOperationException("待确认入口未显示。");
                            store.ClearPending();
                        }
                        if(frame==counts.Length-1) {
                            panel.Render(Path.Combine(output,"overview-small.png"),minWidth,minHeight);
                            panel.Render(Path.Combine(output,"overview-wide.png"),1380,800);
                            status.paused=true;status.manuallyPaused=true;
                            panel.Render(Path.Combine(output,"overview-stopped.png"));
                            status.paused=false;status.manuallyPaused=false;
                            var navigation=panel.E<ListBox>("Navigation");
                            foreach(var page in new[]{"ActivityPage","HarvestPage","SettingsPage","GlobalSettingsPage"}) {
                                navigation.SelectedValue=page;
                                panel.Render(Path.Combine(output,page+".png"));
                            }
                            navigation.SelectedValue="Overview";
                            var tabs=panel.E<TabControl>("RecordTabs");
                            tabs.SelectedValue="HarvestPage";
                            panel.Render(Path.Combine(output,"overview-harvest.png"));
                            tabs.SelectedIndex=0;
                            panel.Render(Path.Combine(output,"overview-narrow.png"),minWidth+15,minHeight);
                            panel.E<Button>("NavigationMenu").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            panel.Render(Path.Combine(output,"overview-menu.png"),minWidth,minHeight);
                        }
                        if(frame==4) {
                            panel.E<Button>("ViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            var surface=panel.E<Border>("RootSurface");
                            var width=(int)panel.Window.Width;
                            surface.Measure(new Size(width,double.PositiveInfinity));
                            panel.Render(Path.Combine(output,"readme-mini.png"),width,(int)Math.Ceiling(surface.DesiredSize.Height));
                            panel.E<Button>("MiniViewModeButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                    }
                }
                var globalPath=@"C:\WuwaTappoGlobal\WuwaTappo.exe";
                var global=Instances.Open(root,Instances.Key(globalPath));
                RuntimeStore.AtomicWrite(Path.Combine(global.Root,"config.local.json"),new Settings {appPath=globalPath});
                store.Write("managed-instances.json",new[]{new Instances.ManagedEntry {id="",name="桌宠 1"},new Instances.ManagedEntry {id=global.InstanceId,name="桌宠 2"}});
                using(var panel=new Panel(store,preview:true,managed:true)) {
                    panel.Render(Path.Combine(output,"overview-dual.png"));
                    panel.E<ListBox>("Navigation").SelectedValue="SettingsPage";
                    panel.Render(Path.Combine(output,"SettingsDual.png"));
                    panel.E<ListBox>("Navigation").SelectedValue="GlobalSettingsPage";
                    panel.Render(Path.Combine(output,"GlobalSettingsDual.png"));
                    panel.E<ListBox>("Navigation").SelectedValue="SettingsPage";
                    panel.RemoveSelectedInstance(name=>true).GetAwaiter().GetResult();
                    panel.E<ListBox>("Navigation").SelectedValue="Overview";
                    panel.Render(Path.Combine(output,"overview-after-removal.png"));
                }
                using(var panel=new Panel(new RuntimeStore(Path.Combine(root,"fresh")),preview:true,managed:true))
                    panel.Render(Path.Combine(output,"overview-unconfigured.png"));
            } finally {
                // Only remove the unique fixture directory created by this invocation.
                var target=Path.GetFullPath(root);
                if(target.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)&&
                    Path.GetFileName(target).StartsWith("tappo-readme-",StringComparison.Ordinal)) Directory.Delete(target,true);
            }
        }
        static ClaimEntry PreviewReward(string operationId,DateTimeOffset time,string name,string type,string rarity) {
            return ClaimEntry.FromReceipt(operationId,time.ToUnixTimeMilliseconds(),
                new RewardDetails {assetName=name,assetType=type,rarity=rarity});
        }
    }
}
