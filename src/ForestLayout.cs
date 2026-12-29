using System;

// Generate the footprint separately from terrain and transient obstructions.
// The same beacon always previews the same slots, including after a cut.
public sealed class ForestLayout
{
    const int Reach=4;
    const byte Queued=1, Closed=2, Tree=3, Glade=4;
    int originX,originZ,side;
    byte[] cells;
    int[] queue;
    uint state;

    uint Next()
    {
        // A private stream never changes Unity's gameplay RNG.
        state^=state<<13;
        state^=state>>17;
        state^=state<<5;
        return state;
    }

    int Neighbours(int cell)
    {
        int x=cell%side,z=cell/side,near=0;
        for(int j=Math.Max(0,z-1);j<=z+1 && j<side;j++)
            for(int i=Math.Max(0,x-1);i<=x+1 && i<side;i++)
                if(cells[j*side+i]==Tree)near++;
        return near;
    }

    public bool Contains(int x,int z)
    {
        x-=originX;
        z-=originZ;
        return (uint)x<(uint)side && (uint)z<(uint)side && cells[z*side+x]==Tree;
    }

    public void Build(int x,int z,int radius)
    {
        int width=radius*2+1;
        if(side==width && originX==x-radius && originZ==z-radius)return;
        side=width;
        originX=x-radius;
        originZ=z-radius;
        int size=side*side;
        if(cells==null || cells.Length<size){
            int capacity=Math.Max(size,cells==null?64:cells.Length*2);
            cells=new byte[capacity];
            queue=new int[capacity];
        }else Array.Clear(cells,0,size);
        state=unchecked((uint)x*73856093u ^ (uint)z*19349663u ^ 0x9e3779b9u);
        if(state==0)state=1;
        // Keep the original sites and their random sequence for saved orders.
        int count=1,trunks=0;
        queue[0]=radius*side+radius;
        while(count>0){
            int index=(int)(Next()%(uint)count);
            int cell=queue[index];
            queue[index]=queue[--count];
            if(cells[cell]>=Closed)continue;
            trunks++;
            cells[cell]=Tree;
            int cx=cell%side,cz=cell/side;
            // Use circular clearances. Square exclusions create straight
            // rows of trunks around the first few random sites.
            uint choice=Next();
            int gap=(int)(choice&3);
            bool glade=gap==3 && (choice&4)==0;
            int minimum=(gap+1)*(gap+1);
            for(int j=Math.Max(0,cz-Reach);j<=cz+Reach && j<side;j++)
                for(int i=Math.Max(0,cx-Reach);i<=cx+Reach && i<side;i++){
                    int k=j*side+i;
                    if(cells[k]>=Closed)continue;
                    int d=(i-cx)*(i-cx)+(j-cz)*(j-cz);
                    if(d<minimum){
                        cells[k]=glade?Glade:Closed;
                    }else if(d<=Reach*Reach+Reach && cells[k]==0 &&
                             (i-radius)*(i-radius)+(j-radius)*(j-radius)<=radius*radius){
                        cells[k]=Queued;
                        queue[count++]=k;
                    }
                }
        }

        // Reuse the empty queue. Keep some of the widest gaps as clearings
        // whenever there is enough room to add three sites per original tree.
        int glades=size;
        for(int i=0;i<size;i++){
            if(cells[i]!=Closed && cells[i]!=Glade)continue;
            int dx=i%side-radius,dz=i/side-radius;
            if(dx*dx+dz*dz>radius*radius)continue;
            if(cells[i]==Glade)queue[--glades]=i;
            else queue[count++]=i;
        }
        int area=trunks+count+(size-glades);
        // Avoid solid patches on small or unusually dense plots.
        int extra=Math.Min(trunks*3,area*3/4-trunks);
        if(extra>count){
            Array.Copy(queue,glades,queue,count,size-glades);
            count+=size-glades;
        }
        for(int i=0;i<extra;i++){
            // Prefer a less crowded spot among a few random candidates.
            // This still permits adjacent trunks, with no fixed corridors.
            int index=(int)(Next()%(uint)count);
            int best=Neighbours(queue[index]);
            for(int tryNo=1;tryNo<5 && best>0;tryNo++){
                int next=(int)(Next()%(uint)count);
                int near=Neighbours(queue[next]);
                if(near<best){index=next;best=near;}
            }
            cells[queue[index]]=Tree;
            queue[index]=queue[--count];
        }
    }
}
