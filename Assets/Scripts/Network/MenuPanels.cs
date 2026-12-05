using System;
namespace SaltLine
{
    [Flags]
    public enum MenuPanel
    {
        None=0, Overlay=1, Aim=2, Tracking=4, Flight=8,
        Character=16, Weapon=32, Players=64, Training=128, Vehicles=256, All=511
    }
    public static class MenuPanels
    {
        public static int Mask(string[] panels,int level,bool canAddBot)
        {
            if(panels==null)return level==2?511:level==1?63:0;
            int mask=0;
            foreach(string panel in panels)
                mask|=panel switch {
                    "overlay"=>1,"aim"=>2,"tracking"=>4,"flight"=>8,
                    "character"=>16,"weapon"=>32,"players"=>64,"training"=>128,"vehicles"=>256,_=>0};
            return mask;
        }
    }
}
