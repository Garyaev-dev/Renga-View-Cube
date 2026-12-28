using static ViewCubeOverlay.OverlayPlacement;
partial class Lab
{
    record struct RECT(int Left,int Top,int Right,int Bottom) {
        public int W=>Right-Left;
        public int H=>Bottom-Top;
        public RECT At(int x,int y)=>new(x,y,x+W,y+H);
        public bool Contains(RECT a)=>a.Left>=Left && a.Right<=Right && a.Top>=Top && a.Bottom<=Bottom;
    }
    static readonly RECT main=new(0,0,3440,1392), left=new(-1080,0,0,1872), right=new(3440,0,6000,1368);
    static Dictionary<int,(RECT bounds,RECT work)> screens;
    static int primary, failed, empty;
    static void Reset() {
        screens=new(){[1]=(new(0,0,3440,1440),main),[2]=(new(-1080,0,0,1920),left),[3]=(new(3440,0,6000,1440),right)};
        primary=1; failed=empty=0; moves=0;
    }
    static IntPtr MonitorFromRect(ref RECT a,uint flags) {
        if(flags==2) return primary; // Scripted nearest for the owner or dialog
        // Win32 selects the monitor with the largest intersection. No nearest
        // fallback for a saved rectangle which is completely off the desktop.
        int monitor = 0;
        long best = 0;
        foreach (var p in screens) {
            var b = p.Value.bounds;
            long width = Math.Max(0L, (long)Math.Min(b.Right,a.Right) - Math.Max(b.Left,a.Left));
            long height = Math.Max(0L, (long)Math.Min(b.Bottom,a.Bottom) - Math.Max(b.Top,a.Top));
            long overlap = width * height;
            if (overlap > best) { monitor = p.Key; best = overlap; }
        }
        return monitor;
    }
    static bool GetMonitorInfo(IntPtr id,ref MONITORINFO info) {
        if(id==failed || !screens.TryGetValue((int)id,out var screen)) return false;
        info.Work=id==empty ? default : screen.work;
        return true;
    }
    double dpi=1,ownerDpi=1,_dockOffsetX,_dockOffsetY;
    bool _userMovedWindow=true, _isDragging=false;
    double MaxWidth=double.PositiveInfinity,MaxHeight=double.PositiveInfinity;
    (double WindowWidth,double WindowHeight) m_settings=(BaseWindowWidth,BaseWindowHeight);
    RECT owner=new(0,0,3300,1300);
    static RECT box;
    static int moves;
    static bool GetWindowRect(IntPtr _,out RECT r) {r=box;return true;}
    bool TryGetDockRects(out RECT a,out RECT b){a=owner;b=box;return true;}
    double OwnerScale()=>ownerDpi;
    class WindowInteropHelper { public WindowInteropHelper(Lab l){} public IntPtr Handle=>1; }
    static class VisualTreeHelper {
        internal static (double DpiScaleX,double DpiScaleY) GetDpi(Lab l)=>(l.dpi,l.dpi);
    }
    static void SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int v,uint flags) {
        if(flags!=0x215)throw new Exception("position flags");
        moves++; box=box.At(x,y);
    }
    enum WindowState{Normal}
    class Window:Lab {
        internal bool IsVisible=>true;
        internal new WindowState WindowState=>Lab.WindowState.Normal;
        internal double MinWidth=>DefaultMinWidth;
        internal double MinHeight=>DefaultMinHeight;
        internal Window(double d) { ((Lab)this).dpi=d; }
        internal void UpdateLayout()=>Resize(DefaultWidth,DefaultHeight);
    }
    protected void Resize(double w,double h) {
        box=new(box.Left,box.Top,box.Left+(int)Math.Round(dpi*Math.Min(w,MaxWidth)),
                    box.Top+(int)Math.Round(dpi*Math.Min(h,MaxHeight)));
    }
    void Layout()=>Resize(m_settings.WindowWidth,m_settings.WindowHeight);
    void Pin(int x,int y) => (_dockOffsetX,_dockOffsetY)=Capture(new(owner.Right,owner.Bottom),new(x,y),ownerDpi);
    void Tick() {
        var before=(_dockOffsetX,_dockOffsetY,_userMovedWindow,m_settings);
        PositionOverRenga();
        Check(before==(_dockOffsetX,_dockOffsetY,_userMovedWindow,m_settings),"saved values changed");
    }
    static void Check(bool ok,string s) {if(!ok) throw new Exception(s);}
    static int risks;
    static void Risk(bool risk,string s) {
        if(risk) risks++;
        Console.WriteLine((risk?"RISK ":"PASS ")+s);
    }
    static int Main() {
        foreach(double o in new[]{1,1.25,1.5,2})
        foreach(double d in new[]{1,1.25,1.5,2})
        foreach(int id in new[]{2,3}){
            Reset(); var l=new Lab{ownerDpi=o,dpi=d};
            box=default; l.Layout();
            int x=id==2?-200:5300;
            l.Pin(x,900); l.Tick();
            Check(box.Right==x && box.Bottom==900 && screens[id].work.Contains(box),"restore");
            var old=screens[id]; screens.Remove(id); l.Tick();
            Check(main.Contains(box) && box.Right==3300-(int)(16*o),"fallback");
            l.dpi=o; l.Layout(); l.Tick(); Check(main.Contains(box),"resize");
            screens[id]=old; l.Tick(); l.dpi=d; l.Layout(); l.Tick();
            Check(box.Right==x && box.Bottom==900 && old.work.Contains(box),"reconnect");
        }
        Console.WriteLine("PASS 32 owner/overlay DPI pairs x side: 100/125/150/200%, negative X and right, unplug and reconnect");
        Reset();var a=new Lab(); box=default;a.Layout();a.Pin(3000,1100);
        a.owner=new(3500,0,5900,1300);primary=3;a.dpi=a.ownerDpi=1.5;a.Layout();a.Tick();
        Check(box.Right==5450 && box.Bottom==1000 && right.Contains(box),"owner transition");
        primary=1;a.owner=new(0,0,3300,1300);a.dpi=a.ownerDpi=1;a.Layout();a.Tick();
        Check(box.Right==3000 && box.Bottom==1100,"return");
        Console.WriteLine("PASS moving owner 100% -> 150% -> 100% preserves relative DIP offset");
        a.Pin(-200,900);a.Tick();var saved=box;var screen=screens[2];screens.Remove(2);
        foreach(var mode in new[]{"no monitor","no info","zero work"}) {
            primary=mode=="no monitor"?0:1; failed=mode=="no info"?1:0;empty=mode=="zero work"?1:0;
            moves=0;a.Tick();Check(moves==0 && box==saved,"no display");
        }
        primary=1;failed=empty=0;a.Tick();Check(main.Contains(box),"recovery");
        Console.WriteLine("PASS missing owner monitor, failed info, empty work: hold position then recover");
        foreach(bool stale in new[]{true,false}){
            screens[2]=screen;box=saved;failed=stale?2:0;empty=stale?0:2;moves=0;
            a.Tick();a.Tick();
            Risk(!main.Contains(box),$"secondary {(stale?"info failure":"empty work")}, owner valid: moves={moves} in 2 ticks, x={box.Left}");
            screens.Remove(2);a.Tick();Check(main.Contains(box),"stale cleared");
            failed=empty=0; screens[2]=screen; a.Tick();
            Check(box==saved,"did not restore saved offsets after monitor returned");
        }
        Reset(); a.Pin(0,900);a.Tick();int before=box.Left;
        a.Pin(1,900);a.Tick();
        Risk(before != -196 || box.Left != before,$"seam: preferred right 0 -> 1 px, actual left {before} -> {box.Left} px");
        a.Pin(170,900);a.Tick();
        Check(main.Contains(box),"majority should move to primary");
        a.dpi=2;a.Layout();a.Tick();
        Check(main.Contains(box),"mixed DPI seam oscillation");
        a.dpi=1;a.Layout();
        Console.WriteLine("PASS majority transition stays stable across overlay DPI changes");
        Reset();var shortWork=new RECT(3440,0,4720,680);
        screens[3]=(new(3440,0,4720,720),shortWork);
        a.m_settings=(BaseWindowWidth*MaxScale,BaseWindowHeight*MaxScale);
        a.Pin(4700,675);a.Layout();a.Tick();Check(shortWork.Contains(box),"initial");
        a.dpi=2;a.Layout();Console.WriteLine($"AFTER DPI 200% before reflow {box.W}x{box.H}, bottom={box.Bottom}, work bottom=680");
        a.Tick();a.Layout();a.Tick();Check(shortWork.Contains(box),"fit");
        Console.WriteLine($"PASS 1280x720 work 1280x680 after layout {box.W}x{box.H}, bottom={box.Bottom}");
        screens.Remove(3);a.Tick();a.dpi=1;a.Layout();a.Tick();a.Layout();a.Tick();
        Check(main.Contains(box) && box.W==353 && box.H==396,"restore size");
        Console.WriteLine("PASS saved scale 1.8 restored to 353x396 at 100%");
        foreach(int width in new[]{1280,1080,900,720}){
            Reset(); var work=new RECT(0,0,width,width==1280?680:1800);
            screens[1]=(work,work);box=new(3500,200,4932,1320);
            FitSettingsWindow(new Window(2));
            Risk(!work.Contains(box),$"settings 200%, work width {width}, window {box.W}x{box.H}, overflow X={Math.Max(0,box.Right-width)}");
        }
        Console.WriteLine($"Simulated only. Risk observations: {risks}. Exit 2 for risks, 1 for execution error.");
        return risks>0?2:0;
    }
}
