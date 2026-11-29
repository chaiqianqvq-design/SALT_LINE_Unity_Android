using UnityEngine;

namespace SaltLine
{
    public sealed partial class GameLauncher
    {
        static string FeedName(string name)
        {
            if(string.IsNullOrEmpty(name))return "玩家";
            // Cap visible glyphs; player names remain unchanged in room and score lists.
            return name.Length>9?name.Substring(0,8)+"…":name;
        }
        static void DrawFeedWeapon(Rect area,byte weapon)
        {
            var spec=Weapons.Get(weapon);
            void Bar(float x,float y,float width,float height)
            {
                GUI.DrawTexture(new Rect(area.x+x*area.width,area.y+y*area.height,
                    width*area.width,height*area.height),Texture2D.whiteTexture);
            }
            switch(spec.Kind)
            {
                case WeaponClass.Knife:
                    Bar(.05f,.52f,.24f,.18f);Bar(.26f,.26f,.04f,.65f);
                    Bar(.3f,.38f,.54f,.25f);Bar(.84f,.38f,.12f,.12f);
                    break;
                case WeaponClass.Pistol:
                    Bar(.1f,.23f,.77f,.21f);Bar(.1f,.43f,.2f,.52f);
                    Bar(.30f,.50f,.26f,.09f);Bar(.52f,.4f,.04f,.18f);
                    break;
                case WeaponClass.Sniper:
                    Bar(.02f,.4f,.54f,.20f);Bar(.55f,.45f,.43f,.075f);
                    Bar(.35f,.08f,.34f,.14f);Bar(.40f,.22f,.04f,.18f);
                    Bar(.56f,.22f,.04f,.18f);Bar(.36f,.60f,.09f,.33f);
                    Bar(.57f,.58f,.12f,.24f);
                    break;
                default:
                    Bar(.03f,.44f,.20f,.27f);Bar(.22f,.30f,.43f,.22f);
                    Bar(.63f,.36f,.34f,.08f);Bar(.36f,.52f,.075f,.38f);
                    if(weapon==0)
                    {
                        Bar(.51f,.52f,.10f,.20f);Bar(.54f,.70f,.10f,.15f);
                        Bar(.58f,.83f,.10f,.12f);
                    }
                    else
                    {
                        Bar(.52f,.52f,.1f,.38f);Bar(.86f,.32f,.13f,.15f);
                    }
                    break;
            }
        }
    }
}
