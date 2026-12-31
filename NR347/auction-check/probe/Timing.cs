using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
[BepInPlugin("nr.auction.timing","Auction Timing","1.0.0")]
public class Timing:BasePlugin {
 static string dir;
 static readonly Stopwatch clock=Stopwatch.StartNew();
 static readonly List<string> events=new();
 static long start=-1,lastFrame,flush;
 static bool pending;
 static int seq;
 static void Record(string name,long ms=0){
 long now=clock.ElapsedMilliseconds;
 if(name=="homegarageSpot.EnterCarAuctionAsync"||name=="customization_carAuction.Awake"||name=="customization_carAuction.CarAuctionStartSequenceAsync"){
 if(start<0||now-start>30000){start=now;seq++;lastFrame=now;flush=now+1500;}
 }
 if(start<0||now-start>120000||events.Count>=5000)return;
 events.Add($"{seq} {now-start} {ms} {name}"); pending=true;
 }
 public static void Before(MethodBase __originalMethod,out long __state){
 __state=clock.ElapsedMilliseconds;
 string n=__originalMethod.DeclaringType.Name+"."+__originalMethod.Name;
 if(__originalMethod.Name!="MoveNext" && __originalMethod.Name!="carAuctionPapers_update")Record(n);
 }
 public static void After(MethodBase __originalMethod,long __state){
 long elapsed=clock.ElapsedMilliseconds-__state;
 if(elapsed>=2||__originalMethod.Name=="MoveNext")Record(__originalMethod.DeclaringType.Name+"."+__originalMethod.Name+".end",elapsed);
 }
 public static void Frame(){
 long now=clock.ElapsedMilliseconds;
 if(start>=0&&now-start<120000&&now-lastFrame>50)Record("FRAME_GAP",now-lastFrame);
 lastFrame=now;
 if(pending&&now>=flush){
 try{File.AppendAllLines(Path.Combine(dir,"AuctionTiming.log"),events);events.Clear();var flag=Path.Combine(dir,"AuctionTiming.once");if(File.Exists(flag))File.Move(flag,flag+".done",true);}catch{}
 pending=false;flush=now+2000;
 }
 }
 public override void Load(){
 dir=Paths.BepInExRootPath;
 var flag=Path.Combine(dir,"AuctionTiming.once");
 if(!File.Exists(flag))return;
 var h=new Harmony("nr.auction.timing");
 int count=0;
 void Attach(Type t,string names){
 foreach(var m in t.GetMethods(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)){
 if(!(" "+names+" ").Contains(" "+m.Name+" "))continue;
 try{h.Patch(m,new HarmonyMethod(typeof(Timing),nameof(Before)),new HarmonyMethod(typeof(Timing),nameof(After)));count++;}
 catch(Exception e){Log.LogWarning(m.Name+" "+e.Message);}
 }
 }
 var a=typeof(customization_carAuction);
 Attach(typeof(homegarageSpot),"EnterCarAuctionAsync FadeToBlackForAuctionAsync");
 Attach(a,"Awake CarAuctionStartSequenceAsync setupCarsForSale getNewCarsForSale spawnCarsForSale loadCarsForSale carAuctionPapers_start carAuctionPapers_update saveCarsForSale carAuctionViewCar leaveAuction");
 Attach(typeof(CarParent),"spawnShopCar ShopCarSpawn");
 Attach(typeof(carAuction_auctionPaper),"updateData");
 foreach(var t in new[]{a,typeof(CarParent),typeof(homegarageSpot)})
 foreach(var nested in t.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic))
 if(nested.Name.Contains("CarsForSale")||nested.Name.Contains("ShopCar")||nested.Name.Contains("EnterCarAuction")||nested.Name.Contains("CarAuctionStartSequence"))Attach(nested,"MoveNext");
 AddComponent<FrameTime>();
 File.AppendAllText(Path.Combine(dir,"AuctionTiming.log"),$"Session {DateTime.Now:s} hooks={count} # visit elapsed_ms duration_ms event\n");
 Log.LogInfo("Ready, methods="+count);
 }
}
public class FrameTime:UnityEngine.MonoBehaviour{
 public FrameTime(IntPtr p):base(p){}
 public void Update()=>Timing.Frame();
}

