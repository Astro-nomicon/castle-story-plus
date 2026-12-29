$ErrorActionPreference='Stop'
$file=Join-Path $PSScriptRoot '..\..\src\ForestLayout.cs'
Add-Type -TypeDefinition ((Get-Content $file -Raw)+@'

public static class LayoutTest {
    // Sites from the previous test build at the same beacon and radius.
    static void CheckDensity(ForestLayout plan,int radius,int[,] original){
        plan.Build(599,427,radius);
        for(int i=0;i<original.GetLength(0);i++)
            if(!plan.Contains(599+original[i,0],427+original[i,1]))
                throw new Exception("Lost an existing site at radius "+radius);
        int count=0;
        for(int x=-radius;x<=radius;x++)
            for(int z=-radius;z<=radius;z++)
                if(plan.Contains(599+x,427+z))count++;
        if(count!=4*original.GetLength(0))throw new Exception("Wrong density at radius "+radius);
    }

    public static string Run() {
        int[] gaps=new int[4];
        int total=0,surrounded=0;
        var plan=new ForestLayout();
        CheckDensity(plan,5,new int[,]{
            {-4,-3},{-4,3},{-2,3},{0,-4},{0,-3},{0,0},{2,3},{4,-3},{4,-1}
        });
        CheckDensity(plan,9,new int[,]{
            {-8,4},{-7,-5},{-7,-1},{-6,3},{-5,3},{-3,-5},{-3,-3},{-3,0},{-3,7},{-3,8},
            {-2,-7},{-1,-6},{-1,-3},{-1,3},{-1,7},{0,0},{0,6},{2,-8},{3,3},{3,7},
            {4,-7},{4,-1},{5,-3},{5,1},{6,6},{7,1},{7,4},{7,5}
        });
        for(int i=0;i<160;i++){
            int cx=i*7,cz=987-i*3,r=i%27;
            var other=new ForestLayout();
            other.Build(cx,cz,r);
            plan.Build(cx,cz,r);
            // A cached calculation and a fresh one must agree, even after
            // many previous cursor moves and small/large resizes.
            plan.Build(cx,cz,r);
            if(!plan.Contains(cx,cz))throw new Exception("No central site");
            for(int x=cx-r-1;x<=cx+r+1;x++)
                for(int z=cz-r-1;z<=cz+r+1;z++){
                    bool found=plan.Contains(x,z);
                    if(found!=other.Contains(x,z))throw new Exception("Layout changed");
                    if(!found)continue;
                    if((x-cx)*(x-cx)+(z-cz)*(z-cz)>r*r)throw new Exception("Outside radius");
                    total++;
                    if(plan.Contains(x-1,z) && plan.Contains(x+1,z) &&
                       plan.Contains(x,z-1) && plan.Contains(x,z+1))surrounded++;
                    int closest=5;
                    for(int dx=-4;dx<=4;dx++)
                        for(int dz=-4;dz<=4;dz++){
                            if(dx==0 && dz==0 || !plan.Contains(x+dx,z+dz))continue;
                            closest=Math.Min(closest,(int)Math.Round(Math.Sqrt(dx*dx+dz*dz)));
                        }
                    if(closest>4 && r>=4)throw new Exception("Isolated tree on open land");
                    if(closest<=4)gaps[closest-1]++;
                }
        }
        foreach(int count in gaps)if(count<100)throw new Exception("Missing gap size");
        const int previousTotal=11807; // Same 160 layouts before densification.
        if(total<3.9*previousTotal || total>4*previousTotal)throw new Exception("Wrong total density");
        // Uniform random additions surrounded 3049 of these 47165 sites.
        if(surrounded>total/100)throw new Exception("Too many fully surrounded trees");
        return "PASS 160 layouts, "+total+" sites, "+surrounded+" surrounded, nearest gaps 0/1/2/3: "+String.Join("/",gaps);
    }
}
'@)
[LayoutTest]::Run()
