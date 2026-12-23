using System.Numerics;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Overlay.Plugins;

namespace POE2Radar.Overlay.Platform;

internal sealed class Approach
{
    Poe1Goals.Connector? connector;
    PathCell goal;
    long escapeUntil;
    Vector2 escapeAim;
    int escapeTries;

    public static void Steer(Context c,Vector2 aim)
    {
        var center=new Vector2(c.Panels.Width/2f,c.Panels.Height/2f);
        var matrix=MapProjection.PanelTransform(Vector2.Zero,Vector2.Zero,c.Settings.MoveScale*c.Panels.Height/1080f);
        var d=Vector2.TransformNormal(aim,matrix);
        var p=center+d/Math.Max(1,Math.Max(Math.Abs(d.X)/(center.X*.8f),Math.Abs(d.Y)/(center.Y*.64f)));
        var offset=p-center;
        if(offset.Length()<90)
        {
            if(offset.LengthSquared()<1) offset=new Vector2(0,-1);
            p=center+Vector2.Normalize(offset)*90;
        }
        p.X=Math.Clamp(p.X,8,c.Panels.Width-9);
        p.Y=Math.Clamp(p.Y,8,c.Panels.Height-9);
        c.Input.Move(p.X,p.Y);
        c.Input.Key(81,true);
    }

    public bool InRange(Context c,Vector2 position,bool labelled,float reach=0)
    {
        var distance=Vector2.Distance(c.Game.Grid,position);
        float limit=reach>0?reach:(labelled?c.Settings.LookAhead:3);
        if(distance<=limit)
        {
            c.Input.Key(81,false);
            connector=null;
            escapeUntil=0;
            return reach>0 || labelled;
        }
        if(escapeUntil!=0 && c.Now<escapeUntil && escapeAim.LengthSquared()>9)
        {
            Steer(c,escapeAim);
            return false;
        }
        escapeUntil=0;
        if(c.Game.Map is {} map && position.X>=0 && position.Y>=0 && position.X<map.Width && position.Y<map.Height)
        {
            var cell=new PathCell((int)position.X,(int)position.Y);
            if(connector==null || goal!=cell)
            {
                goal=cell;
                connector=new(map,cell,c.Settings.WallClearance);
            }
            var player=new PathCell((int)c.Game.Grid.X,(int)c.Game.Grid.Y);
            if(connector.Trace(player,out var path)=="ready" &&
               Poe1ExploreInput.Aim(c.Game,c.Settings.LookAhead,path) is {} aim &&
               aim.LengthSquared()>=16)
            {
                Steer(c,aim);
                return false;
            }
        }
        var direct=position-c.Game.Grid;
        if(direct.LengthSquared()>1)
        {
            Steer(c,direct);
            return false;
        }
        c.Input.Key(81,true);
        return false;
    }

    public bool RunTo(Context c,Vector2 position,float close)
    {
        if(Vector2.Distance(c.Game.Grid,position)<=close)
        {
            c.Input.Key(81,false);
            connector=null;
            escapeUntil=0;
            return true;
        }
        InRange(c,position,false,close);
        return false;
    }

    public void Unstick(Context c,Vector2? toward=null)
    {
        c.Input.Key(81,false);
        escapeTries++;
        var here=c.Game.Grid;
        var direction=toward??Vector2.UnitX;
        if(direction.LengthSquared()<1) direction=Vector2.UnitX;
        float angle=MathF.Atan2(direction.Y,direction.X);
        float best=0;
        Vector2 chosen=default;
        for(int i=0;i<12;i++)
        {
            float a=angle+i*MathF.PI/6;
            var point=here+new Vector2(MathF.Cos(a),MathF.Sin(a))*15;
            PathCell end=new((int)point.X,(int)point.Y);
            if(Poe1ExploreInput.Aim(c.Game,16,[new((int)here.X,(int)here.Y),end]) is not {} delta ||
               delta.LengthSquared()<25) continue;
            float preferred=(escapeTries%3) switch {1=>MathF.PI/2,2=>-MathF.PI/2,_=>MathF.PI};
            float score=delta.Length()*(1+.6f*MathF.Cos(a-angle-preferred));
            if(score<=best) continue;
            best=score;
            chosen=delta;
        }
        c.Recover();
        if(best>0)
        {
            escapeAim=chosen;
            escapeUntil=c.Now+550;
            Steer(c,chosen);
        }
        else
        {
            escapeUntil=0;
            Steer(c,direction.LengthSquared()>1?direction:new Vector2(0,-12));
        }
    }
}
