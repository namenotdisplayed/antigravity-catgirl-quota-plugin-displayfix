using System;
using System.Windows;

internal sealed class EdgeDock {
    internal enum BubbleTail { Original, BottomLeft, TopLeft, Left }
    enum Edge { Left, Right, Top, Bottom }
    Edge edge=Edge.Right;
    internal bool IsLeft { get { return edge==Edge.Left; } }
    double fraction=1;
    internal string EdgeName { get { return edge.ToString(); } }
    internal double Fraction { get { return fraction; } }
    internal bool Restore(string edgeName,double savedFraction) {
        Edge parsed;
        if(string.IsNullOrWhiteSpace(edgeName) || !Enum.TryParse(edgeName.Trim(),true,out parsed) || !Enum.IsDefined(typeof(Edge),parsed))
            return false;
        if(double.IsNaN(savedFraction) || double.IsInfinity(savedFraction))return false;
        edge=parsed;
        fraction=Math.Min(1,Math.Max(0,savedFraction));
        return true;
    }
    internal static Rect Travel(Size client,Size mascot) {
        double dx=Math.Max(0,client.Width-mascot.Width),dy=Math.Max(0,client.Height-mascot.Height);
        double mx=Math.Min(8,dx/2),my=Math.Min(8,dy/2);
        return new Rect(mx,my,dx-2*mx,dy-2*my);
    }
    internal static Point Clamp(Point p,Rect r) {
        return new Point(Math.Min(r.Right,Math.Max(r.Left,p.X)),Math.Min(r.Bottom,Math.Max(r.Top,p.Y)));
    }
    internal Point Position(Rect r) {
        if(edge==Edge.Left || edge==Edge.Right)return new Point(edge==Edge.Left?r.Left:r.Right,r.Top+fraction*r.Height);
        return new Point(r.Left+fraction*r.Width,edge==Edge.Top?r.Top:r.Bottom);
    }
    internal void Snap(Point p,Rect r) {
        p=Clamp(p,r);
        double left=p.X-r.Left,right=r.Right-p.X,top=p.Y-r.Top,bottom=r.Bottom-p.Y;
        double min=Math.Min(Math.Min(left,right),Math.Min(top,bottom));
        if(min==left || min==right){
            edge=min==left?Edge.Left:Edge.Right;
            fraction=r.Height==0?0:(p.Y-r.Top)/r.Height;
        }else{
            edge=min==top?Edge.Top:Edge.Bottom;
            fraction=r.Width==0?0:(p.X-r.Left)/r.Width;
        }
    }
    internal static Point Bubble(Point p,Size client,Size mascot,Size bubble) {
        double above=p.Y,below=client.Height-p.Y-mascot.Height;
        double left=p.X,right=client.Width-p.X-mascot.Width;
        var limits=new Rect(0,0,Math.Max(0,client.Width-bubble.Width),Math.Max(0,client.Height-bubble.Height));
        if(Math.Max(above,below)<bubble.Height && Math.Max(left,right)>=bubble.Width){
            double x=right>=left?p.X+mascot.Width:p.X-bubble.Width;
            return Clamp(new Point(x,p.Y+(mascot.Height-bubble.Height)/2),limits);
        }
        // The bottom of the artwork only contains the thought-bubble dots.
        double tailOverlap=Math.Min(mascot.Height/4,bubble.Height*32/162);
        double y=above>=bubble.Height || above>=below?p.Y-bubble.Height+tailOverlap:p.Y+mascot.Height;
        return Clamp(new Point(p.X+(mascot.Width-bubble.Width)/2,y),limits);
    }
    internal Point PlaceBubble(Point p,Size client,Size mascot,Size bubble,out BubbleTail tail) {
        tail=BubbleTail.Original;
        if(!IsLeft){
            var pos=Bubble(p,client,mascot,bubble);
            if(edge==Edge.Top && pos.Y>=p.Y+mascot.Height-0.5)tail=BubbleTail.TopLeft;
            return pos;
        }

        var limits=new Rect(0,0,Math.Max(0,client.Width-bubble.Width),Math.Max(0,client.Height-bubble.Height));
        double above=p.Y,below=client.Height-p.Y-mascot.Height;
        // Only the tip may enter the portrait's transparent margin.
        double reach=bubble.Height*(1-5.0/162);
        if(above<reach && below<bubble.Height && client.Width-p.X-mascot.Width>=bubble.Width){
            tail=BubbleTail.Left;
            return Clamp(new Point(p.X+mascot.Width,p.Y+(mascot.Height-bubble.Height)/2),limits);
        }
        bool putAbove=above>=reach || above>=below;
        tail=putAbove?BubbleTail.BottomLeft:BubbleTail.TopLeft;
        double y=putAbove?p.Y-reach:p.Y+mascot.Height;
        return Clamp(new Point(p.X,y),limits);
    }
}
