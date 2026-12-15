using ByteBridge;
using System.Reflection;

// Rasterize only the disputed sample. Reproduce the shader's float32 vertex
// math and snap projected vertices to 1/256 px before testing coverage.
static class SeamRegression {
    readonly record struct Vertex(double X,double Y,double Z,double Nz);

    static Vertex Project(int i,int j) {
        const float time=1991*.014f;
        float tilt=.28f*MathF.Sin(time*.51f),s=MathF.Sin(tilt),c=MathF.Cos(tilt);
        float u=i*(MathF.Tau/128)+time, v=j*(MathF.Tau/48);
        float nx=MathF.Cos(u)*MathF.Cos(v), ny=MathF.Sin(u)*MathF.Cos(v),nz=MathF.Sin(v);
        float x=.58f*MathF.Cos(u)+.215f*nx, y=.58f*MathF.Sin(u)+.215f*ny,z=.215f*nz;
        static double Snap(float a)=>Math.Round(a*256)/256;
        return new(Snap(320+320*(x*.5625f)),Snap(180-180*(c*y-s*z)),s*y+c*z,s*ny+c*nz);
    }

    public static bool Verify(){
        // Match the index periods in the embedded shader, not just the CPU model.
        var code=(string)typeof(DirectXStress).GetField("Scene",BindingFlags.NonPublic|BindingFlags.Static)!.GetRawConstantValue()!;
        if(!code.Contains("float(column%128u)")||!code.Contains("float(row%48u)"))return false;
        double closest=double.PositiveInfinity,normal=0;
        void Triangle(Vertex a,Vertex b,Vertex c){
            double det=(b.X-a.X)*(c.Y-a.Y)-(c.X-a.X)*(b.Y-a.Y);
            if(det==0)return;
            double x=224.5-a.X,y=130.5-a.Y;
            double t=(x*(c.Y-a.Y)-y*(c.X-a.X))/det;
            double u=((b.X-a.X)*y-(b.Y-a.Y)*x)/det;
            double v=1-t-u;
            if(t<0||u<0||v<0)return;
            double depth=a.Z*v+b.Z*t+c.Z*u;
            if(depth>=closest)return;
            closest=depth;
            normal=a.Nz*v+b.Nz*t+c.Nz*u;
        }
        for(int i=0;i<128;i++)for(int j=0;j<48;j++){
            int nextI=(i+1)%128,nextJ=(j+1)%48;
            var a=Project(i,j);
            var c=Project(nextI,nextJ);
            Triangle(a,Project(nextI,j),c);
            Triangle(a,c,Project(i,nextJ));
        }
        return closest<0&&normal<0;
    }
}
