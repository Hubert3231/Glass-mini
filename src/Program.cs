using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading.Tasks; using System.Web.Script.Serialization; using System.Windows.Forms;
using Microsoft.Web.WebView2.Core; using Microsoft.Web.WebView2.WinForms;

static class Program {
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  [STAThread] static void Main(){ ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12; try{ if(!SetProcessDpiAwarenessContext((IntPtr)(-4))) SetProcessDPIAware(); }catch{ SetProcessDPIAware(); } Application.EnableVisualStyles(); Application.Run(new Browser()); }
}
class Tab { public int Id; public string Url="", Title="Nowa karta", Icon=""; public bool Private, Loading; public WebView2 View; public DateTime Seen=DateTime.Now; }
class Item { public string url{get;set;} public string title{get;set;} }
class Data { public string style="classic"; public bool ads=true, noImg=false, sleep=true, autoplay=false;
  public List<Item> history=new List<Item>(), marks=new List<Item>(); public List<string> session=new List<string>(); }

class Browser : Form {
  readonly JavaScriptSerializer js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
  readonly WebView2 ui=new WebView2(); readonly List<Tab> tabs=new List<Tab>(); Tab cur; Data d=new Data(); CoreWebView2Environment env;
  string dir; int nextId=1, overlay; bool full; const int Bar=88;
  static readonly string[] Ads={"doubleclick.net","googlesyndication.com","googleadservices.com","google-analytics.com","adnxs.com","taboola.com","outbrain.com","criteo.com","scorecardresearch.com","hotjar.com","adsrvr.org","rubiconproject.com"};

  public Browser(){
    Text="Glass Mini"; Size=new Size(1200,780); MinimumSize=new Size(640,420); StartPosition=FormStartPosition.CenterScreen;
    var baseDir=AppDomain.CurrentDomain.BaseDirectory;
    dir=File.Exists(Path.Combine(baseDir,"portable.txt"))?Path.Combine(baseDir,"data"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassMini");
    Directory.CreateDirectory(dir);
    try{ d=js.Deserialize<Data>(File.ReadAllText(Path.Combine(dir,"data.json")))??d; }catch{}
    Controls.Add(ui); Resize+=(s,e)=>Arrange(); Load+=async(s,e)=>await Init(); FormClosing+=(s,e)=>Save();
  }
  [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int a,ref int v,int size);
  protected override void OnHandleCreated(EventArgs e){
    base.OnHandleCreated(e);
    int dark=Equals(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0)?1:0;
    int color=dark==1?0x2D2420:0xEEE5DF; BackColor=ColorTranslator.FromWin32(color);
    DwmSetWindowAttribute(Handle,20,ref dark,4); DwmSetWindowAttribute(Handle,35,ref color,4);
    try{ Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath); }catch{}
  }
  async Task Init(){
    try{
      var opt=new CoreWebView2EnvironmentOptions(d.autoplay?"--autoplay-policy=no-user-gesture-required":"");
      env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(dir,"profile"),opt);
      await ui.EnsureCoreWebView2Async(env);
    }catch(Exception ex){ MessageBox.Show("Nie udało się uruchomić WebView2. Zainstaluj „Microsoft Edge WebView2 Runtime”.\n\n"+ex.Message); Close(); return; }
    ui.CoreWebView2.Settings.AreDefaultContextMenusEnabled=false;
    ui.CoreWebView2.WebMessageReceived+=async(s,e)=>await OnUi(js.Deserialize<Dictionary<string,object>>(e.TryGetWebMessageAsString()));
    ui.KeyDown+=Keys_; ui.LostFocus+=(s,e)=>Post(new{type="closeall"});
    ui.CoreWebView2.NavigationCompleted+=async(s,e)=>{
      if(tabs.Count>0)return;
      foreach(var u in d.session) tabs.Add(new Tab{Id=nextId++,Url=u,Title=u}); // lazy: widok powstaje po kliknięciu
      if(tabs.Count==0) await NewTab("",false); else await Select(tabs[0]);
    };
    ui.CoreWebView2.Navigate(new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ui.html")).AbsoluteUri);
    Arrange();
    var t=new Timer{Interval=30000}; t.Tick+=async(s,e)=>await Sleep(); t.Start();
  }
  void Arrange(){
    int bar=Bar*DeviceDpi/96; bool home=cur!=null&&cur.View==null;
    ui.Visible=!full;
    ui.SetBounds(0,0,ClientSize.Width,home?ClientSize.Height:overlay>0?Math.Min(ClientSize.Height,overlay*DeviceDpi/96):bar);
    int top=full?0:bar;
    if(cur?.View!=null) cur.View.SetBounds(0,top,ClientSize.Width,ClientSize.Height-top);
    if(overlay>0||home) ui.BringToFront();
  }
  async Task NewTab(string url,bool priv){ var t=new Tab{Id=nextId++,Url=url,Private=priv}; tabs.Add(t); await Select(t); if(url=="") FocusBar(); }
  void FocusBar(){ ui.Focus(); Post(new{type="focus"}); }
  async Task Select(Tab t){
    if(cur?.View!=null){ cur.View.Visible=false; cur.Seen=DateTime.Now; }
    cur=t;
    if(t.View==null && t.Url!="") await Create(t);
    if(cur!=t)return;
    if(t.View!=null){ t.View.Visible=true; t.View.CoreWebView2.MemoryUsageTargetLevel=CoreWebView2MemoryUsageTargetLevel.Normal; }
    Arrange(); Send();
  }
  async Task Create(Tab t){
    var v=new WebView2{Visible=false}; t.View=v; Controls.Add(v);
    var o=env.CreateCoreWebView2ControllerOptions(); o.IsInPrivateModeEnabled=t.Private;
    await v.EnsureCoreWebView2Async(env,o);
    if(v.IsDisposed)return;
    var c=v.CoreWebView2; v.KeyDown+=Keys_;
    c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
    c.WebResourceRequested+=(s,e)=>{
      // Spotify bez żadnego filtrowania: blokowanie psuje odtwarzanie
      if(Host(c.Source).EndsWith("spotify.com"))return;
      var h=Host(e.Request.Uri);
      if(d.noImg) e.Request.Headers.SetHeader("Save-Data","on");
      if((d.ads&&Ads.Any(a=>h==a||h.EndsWith("."+a))) || (d.noImg&&e.ResourceContext==CoreWebView2WebResourceContext.Image))
        e.Response=env.CreateWebResourceResponse(null,403,"Blocked","");
    };
    c.SourceChanged+=(s,e)=>{ t.Url=c.Source; Send(); };
    c.DocumentTitleChanged+=(s,e)=>{ t.Title=c.DocumentTitle; var h=d.history.FirstOrDefault(x=>x.url==t.Url); if(h!=null)h.title=t.Title; Send(); };
    c.FaviconChanged+=(s,e)=>{ t.Icon=c.FaviconUri; Send(); };
    c.NavigationStarting+=(s,e)=>{ t.Loading=true; Send(); };
    c.NavigationCompleted+=(s,e)=>{ t.Loading=false;
      if(e.IsSuccess&&!t.Private&&c.Source.StartsWith("http")){ d.history.RemoveAll(x=>x.url==c.Source); d.history.Insert(0,new Item{url=c.Source,title=c.DocumentTitle}); if(d.history.Count>1000)d.history.RemoveAt(1000); }
      Send(); };
    c.NewWindowRequested+=async(s,e)=>{
      if(e.WindowFeatures.HasSize)return; // okienka logowania zostają okienkami
      var def=e.GetDeferral(); var n=new Tab{Id=nextId++,Url=e.Uri,Private=t.Private}; tabs.Add(n);
      var old=cur; cur=n; if(old?.View!=null)old.View.Visible=false;
      n.Url=""; await Create(n); e.NewWindow=n.View.CoreWebView2; def.Complete(); n.View.Visible=true; Arrange(); Send(); };
    c.ContainsFullScreenElementChanged+=(s,e)=>{ full=c.ContainsFullScreenElement; if(full){ FormBorderStyle=FormBorderStyle.None; WindowState=FormWindowState.Normal; WindowState=FormWindowState.Maximized; } else { FormBorderStyle=FormBorderStyle.Sizable; } Arrange(); };
    if(t.Url!="") c.Navigate(t.Url);
  }
  static string Host(string u){ return Uri.TryCreate(u,UriKind.Absolute,out var x)?x.Host:""; }
  async Task Close_(Tab t){
    int i=tabs.IndexOf(t); if(i<0)return; tabs.Remove(t); t.View?.Dispose();
    if(tabs.Count==0){ cur=null; await NewTab("",false); } else if(cur==t){ cur=null; await Select(tabs[Math.Min(i,tabs.Count-1)]); } else Send();
  }
  async Task Go(string q){
    q=q.Trim(); if(q=="")return;
    var url=q.Contains("://")?q:(!q.Contains(" ")&&(q.Contains(".")||q.StartsWith("localhost"))?"https://"+q:"https://www.google.com/search?q="+Uri.EscapeDataString(q));
    cur.Url=url;
    if(cur.View==null){ await Create(cur); cur.View.Visible=true; Arrange(); Send(); } else try{ cur.View.CoreWebView2.Navigate(url); }catch{}
    cur.View.Focus();
  }
  async Task OnUi(Dictionary<string,object> m){
    var c=(string)m["c"]; var v=m.ContainsKey("v")?Convert.ToString(m["v"]):""; var w=cur?.View?.CoreWebView2;
    var t=int.TryParse(v,out var id)?tabs.FirstOrDefault(x=>x.Id==id):null;
    switch(c){
      case "go": await Go(v); break;
      case "new": await NewTab("",false); break;
      case "sel": if(t!=null)await Select(t); break;
      case "close": if(t!=null)await Close_(t); break;
      case "back": if(w?.CanGoBack==true)w.GoBack(); break;
      case "fwd": if(w?.CanGoForward==true)w.GoForward(); break;
      case "reload": if(cur.Loading)w?.Stop(); else w?.Reload(); break;
      case "star": if(cur.Url!=""){ if(d.marks.RemoveAll(x=>x.url==cur.Url)==0)d.marks.Add(new Item{url=cur.Url,home=cur.View==null,marks=d.marks.Take(8),title=cur.Title}); Save(); Send(); } break;
      case "set": if(v=="style")d.style=d.style=="classic"?"glass":"classic"; else if(v=="ads")d.ads=!d.ads; else if(v=="noImg")d.noImg=!d.noImg; else if(v=="sleep")d.sleep=!d.sleep; else if(v=="autoplay")d.autoplay=!d.autoplay; Save(); Send(); break;
      case "downloads": if(w!=null){ overlay=0; Arrange(); w.OpenDefaultDownloadDialog(); } break;
      case "clear": d.history.Clear(); if(w!=null)await w.Profile.ClearBrowsingDataAsync(); Save(); break;
      case "overlay": int.TryParse(v,out overlay); Arrange(); break;
      case "suggest": await Suggest(v); break;
    }
  }
  async Task Suggest(string q){
    var list=d.marks.Concat(d.history).Where(x=>(x.url+" "+x.title).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).GroupBy(x=>x.url).Select(g=>g.First()).Take(q==""?8:4).ToList();
    if(q!=""&&!cur.Private) try{
      using(var wc=new WebClient{Encoding=Encoding.UTF8}){
        var raw=await wc.DownloadStringTaskAsync("https://suggestqueries.google.com/complete/search?client=firefox&ie=utf-8&oe=utf-8&hl=pl&q="+Uri.EscapeDataString(q));
        foreach(var s in ((System.Collections.IEnumerable)((object[])js.DeserializeObject(raw))[1]).Cast<string>().Take(5)) list.Add(new Item{url=s,title=""});
      }
    }catch{}
    Post(new{type="sug",q,items=list});
  }
  async Task Sleep(){
    if(!d.sleep)return;
    foreach(var t in tabs.ToList()){
      var c=t.View?.CoreWebView2;
      if(c==null||t==cur||c.IsSuspended||c.IsDocumentPlayingAudio||(DateTime.Now-t.Seen).TotalMinutes<5)continue;
      try{ c.MemoryUsageTargetLevel=CoreWebView2MemoryUsageTargetLevel.Low; await c.TrySuspendAsync(); }catch{}
    }
  }
  void Keys_(object s,KeyEventArgs e){
    Func<Task> a=null;
    if(e.Control&&e.KeyCode==Keys.T)a=()=>NewTab("",false);
    else if(e.Control&&e.Shift&&e.KeyCode==Keys.N)a=()=>NewTab("",true);
    else if(e.Control&&e.KeyCode==Keys.W)a=()=>Close_(cur);
    else if(e.Control&&e.KeyCode==Keys.L)a=()=>{FocusBar();return Task.CompletedTask;};
    else if(e.Control&&e.KeyCode==Keys.Tab)a=()=>Select(tabs[(tabs.IndexOf(cur)+(e.Shift?tabs.Count-1:1))%tabs.Count]);
    else if(e.Control&&e.KeyCode==Keys.D)a=()=>OnUi(new Dictionary<string,object>{{"c","star"}});
    if(a!=null){ e.Handled=true; BeginInvoke(new Action(async()=>await a())); }
  }
  void Post(object o){ ui.CoreWebView2?.PostWebMessageAsJson(js.Serialize(o)); }
  void Send(){
    if(cur==null)return;
    Text=cur.Title+" – Glass Mini";
    Post(new{type="state",d.style,d.ads,d.noImg,d.sleep,d.autoplay,url=cur.Url,loading=cur.Loading,priv=cur.Private,star=d.marks.Any(x=>x.url==cur.Url),
      tabs=tabs.Select(x=>new{id=x.Id,title=x.Title,icon=x.Icon,active=x==cur,priv=x.Private})});
  }
  void Save(){
    d.session=tabs.Where(x=>!x.Private&&x.Url!="").Select(x=>x.Url).ToList();
    try{ File.WriteAllText(Path.Combine(dir,"data.json"),js.Serialize(d)); }catch{}
  }
}
