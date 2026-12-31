using System;
using UnityEngine;

internal sealed partial class HarunaWeather
{
    // Each Haruna hardwood billboard packs nine views, with different column widths.
    private static void BareBranches(Span<Color32> data, string atlas)
    {
        int[] centers = atlas.StartsWith("katsura") ? new[]{71,214,352} :
            atlas.Contains("forest") ? new[]{84,236,377} : new[]{77,229,375};
        for(int row=0;row<3;row++)
        for(int col=0;col<3;col++)
        {
            var rng = new System.Random(531+row*3+col);
            int y0=170*row+6, x0=centers[col];
            int x=x0;
            for(int j=0;j<14;j++)
            {
                int y=y0+j*10, next=x+rng.Next(-2,3);
                Limb(data,x,y,next,y+10,j<6?2:1);
                x=next;
                if(j<3) continue;
                int sign=(j%2)*2-1;
                int reach=Math.Min(44,(15-j)*5);
                int tip=x+sign*rng.Next(reach/2,reach+1);
                int mid=(x+tip)/2;
                Limb(data,x,y,mid,y+9,1);
                Limb(data,mid,y+9,tip,y+28,0);
                Limb(data,mid,y+9,mid+sign*4,y+33,0);
                Limb(data,mid,y+9,tip+sign*6,y+14,0);
            }
        }
    }

    private static void Limb(Span<Color32> data,int x,int y,int tx,int ty,int radius)
    {
        int steps=Math.Max(Math.Abs(tx-x),ty-y);
        for(int i=0;i<=steps;i++)
        {
            int at=(y+(ty-y)*i/steps)*512+x+(tx-x)*i/steps;
            for(int j=-radius;j<=radius;j++) data[at+j]=new Color32(68,65,63,255);
        }
    }
}
