namespace ByteBridge;

// Port of docs/ring/ring.cpp from design/bytebridge-flow (5777de8).
// One strip, separated by duplicate endpoints. The solid inner surface
// keeps a known silhouette, depth and calibrated work behind the strands.
internal static class RingScene {
    internal const int Vertices=4+48*260+620*516+110*320*6;
    internal static uint Pose(float phase)=>0x80000000u|BitConverter.SingleToUInt32Bits(phase);

    // Reproduce std::mt19937(8), including the four samples per sky mote.
    // Upload once. No noise texture, host geometry or per-frame seed changes.
    internal static float[] Seeds(){
        uint[] state=new uint[624];
        state[0]=8;
        for(uint i=1;i<624;i++)state[i]=unchecked(1812433253u*(state[i-1]^(state[i-1]>>30))+i);
        int n=624;
        double Next(){
            if(n==624){
                for(int i=0;i<624;i++){
                    uint v=(state[i]&0x80000000u)|(state[(i+1)%624]&0x7fffffffu);
                    state[i]=state[(i+397)%624]^(v>>1)^((v&1)==0?0:0x9908b0dfu);
                }
                n=0;
            }
            uint y=state[n++];
            y^=y>>11;y^=(y<<7)&0x9d2c5680u;y^=(y<<15)&0xefc60000u;y^=y>>18;
            return (float)y/4294967296d;
        }
        for(int i=0;i<2600*4;i++)Next();
        float[] table=new float[730*4];
        for(int k=0;k<730;k++){
            table[4*k]=(float)(Next()*MathF.Tau);
            table[4*k+1]=(float)(Next()*MathF.Tau);
            double th=Next(),det=Next(),seed=Next();
            table[4*k+2]=(float)(.39+.044*seed+.055*Math.Pow(th,9)+(k>=620?.22*Math.Pow(det,3):0));
            table[4*k+3]=(float)seed;
        }
        return table;
    }

    // Shared shader body keeps both APIs on the same sampling, projection
    // and material. Origin is top left on readback for both integer targets.
    internal const string Source="""
        #ifdef RING_GL
        #define float2 vec2
        #define float3 vec3
        #define float4 vec4
        #define uint2 uvec2
        #define uint3 uvec3
        #define uint4 uvec4
        uniform uint frame, workIterations, pose;
        uniform float clockPhase;
        #else
        cbuffer Constants : register(b0) { uint frame; uint workIterations; float clockPhase; uint pose; };
        #endif

        #ifndef RING_GL
        struct Varying {
            float4 position : SV_Position;
            float4 lightData : TEXCOORD0;
            float4 param : TEXCOORD1;
            nointerpolation uint mesh : TEXCOORD2;
        };
        #endif
        #if !defined(RING_GL) || defined(RING_VS)
        #ifdef RING_GL
        layout(std140) uniform FiberTable { vec4 strands[730]; };
        out Ring {vec4 lightData; vec4 param; flat uint mesh;} o;
        void main(){
            uint id=uint(gl_VertexID);
        #else
        cbuffer FiberTable : register(b1) { float4 strands[730]; };
        Varying VS(uint id:SV_VertexID){
            Varying o;
        #endif
            float tau=6.28318530718;
            float t=clockPhase;
            float4 clipPos;
            o.param=float4(0.,0.,0.,0.);
            o.lightData=o.param;
            o.mesh=0u;
            if(id<4u){
                clipPos=float4(id==1u?3.:-1.,id>=2u?-3.:1.,.96,1.);
            }else{
                id-=4u;
                float a=.49+.34*sin(t+.35), b=-.46+.33*sin(t-.4);
                float ca=cos(a),sa=sin(a),cb=cos(b),sb=sin(b);
                float u,theta,R;
                float2 offset=float2(0.,0.);
                float2 edge=float2(0.,0.);
                float seed=0.,phase=0.,h=0.;
                uint k=0u;
                if(id<12480u){
                    uint j=clamp(id%260u,1u,258u)-1u;
                    u=tau*float((j/2u)%128u)/128.;
                    theta=tau*float((id/260u+j%2u)%48u)/48.;
                    R=.346;
                    o.mesh=1u;
                }else{
                    id-=12480u;
                    bool loose=id>=319920u;
                    uint j;
                    if(loose){
                        id-=319920u;
                        k=620u+id/1920u;
                        j=id/6u%320u;
                        uint corner=clamp(id%6u,1u,4u)-1u;
                        edge=float2(float(corner/2u),float(corner%2u))*2.-1.;
                        u=tau*(float(j)+float(k%12u)/12.)/320.;
                    }else{
                        k=id/516u;
                        j=clamp(id%516u,1u,514u)-1u;
                        edge.y=float(j%2u)*2.-1.;
                        u=tau*(float((j/2u)%256u)/256.+float(k%2u)/7500.);
                    }
                    float4 data=strands[k];
                    h=data.x;phase=data.y;seed=data.w;
                    float wave=5.*u-2.*t+h;
                    theta=h+2.*u-t+.27*sin(wave)+.08*sin(9.*u+phase+t);
                    R=data.z+.013*sin(9.*u+phase+t)+.008*sin(19.*u+phase-t)+.014*cos(6.*theta-13.*u+t);
                    o.mesh=loose?3u:2u;
                }
                float cu=cos(u),su=sin(u),cp=cos(theta),sp=sin(theta);
                float q=1.+cp*R;
                float x=cu*q,y=su*q*ca-sp*R*sa,z=su*q*sa+sp*R*ca;
                float nz=su*cp*sa+sp*ca,ny=su*cp*ca-sp*sa,nx=cu*cp;
                float f=.56*7./(7.-z);
                float2 center=float2(x*cb-y*sb,y*cb+x*sb)*f;
                if(o.mesh==2u){
                    // Expand perpendicular to the projected tangent, including
                    // the derivative of the perspective divide.
                    float d=2.+1.35*cos(5.*u-2.*t+h)+.72*cos(9.*u+phase+t);
                    float dq=-sp*R*d, dz=cp*R*d;
                    float tx=cu*dq-su*q,ty=ca*(su*dq+cu*q)-sa*dz;
                    float tz=sa*(su*dq+cu*q)+ca*dz;
                    float2 tangent=float2(tx*cb-ty*sb,ty*cb+tx*sb)+center*(tz/3.92);
                    float len=max(.00001,length(tangent));
                    offset=float2(-tangent.y,tangent.x)/len*edge.y*((k%47u==0u||k%57u==0u)?.00290:.00221);
                }else if(o.mesh==3u)offset=edge*(.00264+.00165*seed);
                float2 pos=center+offset;
                clipPos=float4(pos.x*(9./16.),-pos.y,.5-.24*z,1.);
                float lit=clamp(.65*nz-.62*ny-.36*nx,0.,1.);
                float pulse=pow(clamp(.5+.5*cos(3.*u-4.*t+phase),0.,1.),12.);
                float band=.5+.5*cos(6.*h-1.6*sin(3.*u-t)+.43*sin(8.*u+t));
                float L=(.24+.81*seed)*(.21+.55*lit+.75*pow(lit,9.)+.5*pow(1.-clamp(nz,0.,1.),3.))*(.26+.9*band);
                float3 col=float3(10.,16.,24.)+float3(136.,185.,229.)*L;
                if(k%57u==0u)col=float3(255.,174.,78.)*(.5+.7*pulse+.28*nz);
                else if(k%47u==0u)col=float3(83.,181.,255.)*(.6+.7*pulse+.18*nz);
                else if(seed>.91)col+=float3(187.,207.,222.)*(pulse*.95);
                // Opaque integer surfaces have no source-over blending. Match
                // the soft edge of the reference dots before quantisation.
                if(o.mesh==3u)col*=.59+1.10*pulse;
                else if(k%57u!=0u && k%47u!=0u)col*=.78+.22*pulse;
                o.lightData=float4(col,nz);
                o.param=o.mesh==1u?float4(cu,su,cp,sp):float4(edge,u,seed);
            }
        #ifdef RING_GL
            gl_Position=vec4(clipPos.x,-clipPos.y,clipPos.z,1.);
        }
        #else
            o.position=clipPos;
            return o;
        }
        #endif
        #endif

        #ifndef RING_VS
        #ifdef RING_GL
        in Ring {vec4 lightData; vec4 param; flat uint mesh;} p;
        layout(location=0) out uvec4 color;
        void main(){
            uint2 xy=uint2(gl_FragCoord.xy);
        #else
        uint4 PS(Varying p):SV_Target{
            uint2 xy=(uint2)p.position.xy;
        #endif
            uint code=xy.x*0x85ebca6bu ^ xy.y*0xc2b2ae35u ^ frame*0x9e3779b9u;
            code^=code>>16u;
            uint tag=(code>>24u)&63u;
            uint4 result=uint4(code&255u,(code>>8u)&255u,(code>>16u)&255u,tag);
            if(p.mesh!=0u && pose!=0u){
                float nz=p.lightData.w;
                float3 col=p.lightData.xyz;
                if(p.mesh==1u){
                    float3 q=p.param.xyz;
                    float3 energy=float3(0.,0.,0.);
                    #ifndef RING_GL
                    [loop]
                    #endif
                    for(uint j=0u;j<workIterations;j++){
                        float3 phase=sin(q.yzx*1.41+clockPhase+float(j)*.033);
                        q=.68*q+phase+.35*cos(q.zxy*1.9-clockPhase);
                        energy+=phase*phase;
                    }
                    col=float3(6.,10.,15.)+energy/float(workIterations)*float3(13.,21.,32.);
                }else{
                    if(p.mesh==2u && nz<-.26)discard;
                    if(p.mesh==3u && dot(p.param.xy,p.param.xy)>1.)discard;
                }
                uint3 rgb=uint3(clamp(col,1.,255.));
                result=uint4(rgb,tag|128u|(nz>0.?64u:0u));
            }
        #ifdef RING_GL
            color=result;
        #else
            return result;
        #endif
        }
        #endif
        """;
}
