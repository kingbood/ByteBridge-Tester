namespace ByteBridge;

// The stress material is independent of the fixed benchmark shader. It uses
// the same integer render target, tag, independent depth/silhouette checks
// and pair verification. Only the RGB channels carry the shading result.
internal sealed unsafe partial class DirectXStress {
    // Encode the projected orbit once per pair. Translation is in vertical
    // clip units, with the same quantized camera distance in both passes.
    internal static uint FlightPose(double seconds) {
        double a=seconds*Math.Tau/16;
        double scale=.875+.095*Math.Cos(2*a);
        double x=.151*Math.Sin(a),y=.061*Math.Sin(2*a);
        return (uint)Math.Round(scale*1024) | ((uint)Math.Round(512+x*1024)<<10)
            | ((uint)Math.Round(512+y*1024)<<20);
    }
    const uint FlowVertices=Vertices+80*160*6+2400*6;
    const string FlowScene="""
        cbuffer Constants : register(b0) { uint frame; uint workIterations; float clockPhase; uint pose; };
        static const float Tau=6.28318530718;
        struct Vertex {
            float4 position : SV_Position;
            float3 normal : NORMAL;
            float4 basis : TEXCOORD0; // cos/sin of major and minor angles
            nointerpolation uint mesh : TEXCOORD1;
            float3 fiber : TEXCOORD2;
        };

        // Integer seeds are shared across the full length of a filament.
        float seed(uint k) {
            k=(k^(k>>16u))*0x7feb352du;
            k=(k^(k>>15u))*0x846ca68bu;
            return float((k^(k>>16u))&65535u)*(1.0/65536.0);
        }
        float2 rot(float2 p,float a) {
            float s=sin(a), c=cos(a);
            return float2(c*p.x-s*p.y,s*p.x+c*p.y);
        }
        float3 tilt(float3 p,float t) {
            p.yz=rot(p.yz,0.25+0.14*sin(t+0.35));
            p.xy=rot(p.xy,pose==0u?-0.46+0.33*sin(t-0.4):t-0.46+0.33*sin(t-0.4));
            return p;
        }
        Vertex VS(uint id : SV_VertexID) {
            Vertex o=(Vertex)0;
            if(id<3u) {
                o.position=float4(id==1u?3.0:-1.0, id==2u?-3.0:1.0, 0.96, 1.0);
                return o;
            }
            id-=3u;
            uint cell=id/6u, i=id%6u;
            uint dx=(i==1u || i==2u || i==4u) ? 1u : 0u;
            uint dy=(i==2u || i==4u || i==5u) ? 1u : 0u;
            float t=clockPhase;
            float u,v,radius;
            float2 offset=0;
            if(cell<6144u) {
                // Both seams share exactly the same vertex calculation.
                u=float((cell%128u+dx)%128u)*(Tau/128.0);
                v=float((cell/128u+dy)%48u)*(Tau/48.0);
                radius=0.226+0.006*cos(6.0*v-13.0*u+t);
                o.mesh=1u;
            } else {
                // Separate, depth-tested strands peel away from the core.
                // Keep all geometry within the CPU verifier's radial bounds.
                cell-=6144u;
                bool mote=cell>=12800u;
                uint k=mote?cell:cell/160u;
                float h=Tau*seed(k+1u), phase=Tau*seed(k+301u);
                u=mote ? Tau*seed(k+601u)+t : float((cell%160u+dx)%160u)*(Tau/160.0);
                v=h+2.0*u-t+0.27*sin(5.0*u-2.0*t+h)+0.08*sin(9.0*u+phase+t);
                float2 edge=2.0*float2(dx,dy)-1.0;
                float width=0.0014+0.0014*seed(k+803u);
                radius=0.231+0.016*seed(k+90u)+0.009*sin(9.0*u+phase+t);
                if(mote) {
                    radius+=0.014*seed(k+48u);
                    offset=edge*width;
                } else {
                    // Ribbon width follows the cross-section, including tilt.
                    v+=edge.y*width*4.0;
                }
                o.mesh=mote?3u:2u;
                o.fiber=float3(edge,seed(k+127u));
            }
            float2 radial=float2(cos(u),sin(u));
            float2 tube=float2(cos(v),sin(v));
            float3 normal=float3(radial*tube.x,tube.y);
            float3 p=tilt(float3(radial*0.575,0)+radius*normal,t);
            o.normal=tilt(normal,t);
            o.basis=float4(radial,tube);
            o.position=float4((p.x+offset.x)*(9.0/16.0),p.y+offset.y,0.5+0.35*p.z,1.0);
            if(pose!=0u){
                float scale=float(pose&1023u)/1024.0;
                float2 shift=(float2((pose>>10u)&1023u,(pose>>20u)&1023u)-512.0)/1024.0;
                o.position.xy=o.position.xy*scale+shift*float2(9.0/16.0,1.0);
                o.position.z+=0.36*(0.875-scale);
            }
            return o;
        }

        uint4 PS(Vertex p) : SV_Target {
            uint2 xy=(uint2)p.position.xy;
            uint code=xy.x*0x85ebca6bu ^ xy.y*0xc2b2ae35u ^ frame*0x9e3779b9u;
            code^=code>>16u;
            uint tag=(code>>24u)&63u;
            if(p.mesh==0u)
                return uint4(code&255u,(code>>8u)&255u,(code>>16u)&255u,tag);
            float3 n=normalize(p.normal);
            float t=clockPhase;
            float u=atan2(p.basis.y,p.basis.x), v=atan2(p.basis.w,p.basis.z);
            float3 light=normalize(float3(-0.45+0.16*cos(t),0.63,-0.76));
            float3 silver=float3(0.58,0.79,1.0);
            float3 copper=float3(1.0,0.55,0.18);
            // Moving bronze and ice-blue rim lights track the flight through space.
            float3 col;
            if(p.mesh!=1u) {
                // The normal of a detached strand cannot stand in for the
                // back side of the solid test surface.
                if(n.z>=0.0 || (p.mesh==3u && dot(p.fiber.xy,p.fiber.xy)>1.0))discard;
                float pulse=pow(saturate(0.5+0.5*cos(3*u-4*t+p.fiber.z*Tau)),10.0);
                float glint=0.14+0.38*saturate(dot(n,light))+0.6*pulse;
                float edge=p.mesh==2u?1.0-p.fiber.y*p.fiber.y:1.0;
                col=(p.fiber.z>0.86?copper:silver)*glint*(0.5+edge);
            } else {
                // Wind the fibers twice per circuit. The local lift varies
                // along their length. Adjacent turns mask the light on the
                // far side of the groove. Evaluate the light path at the
                // calibrated number of steps for both independent renders.
                float h=v-2*u+t;
                h-=0.27*sin(5*u-2*t+h)+0.08*sin(9*u+t+h);
                float groove=6*h-1.6*sin(3*u-t)+0.43*sin(8*u+t);
                float3 q=float3(2*p.basis.xy,p.basis.z)+0.65*n;
                float3 energy=0;
                [loop] for(uint j=0u;j<workIterations;j++) {
                    float3 phase=sin(q.yzx*1.41+t+float(j)*0.033);
                    q=0.68*q+phase+0.35*cos(q.zxy*1.9-t);
                    energy+=phase*phase;
                }
                float grain=dot(energy,float3(0.84,0.54,0.6))/float(workIterations);
                float fine=144*h+2*sin(17*h+4*u-t)+0.85*sin(27*u+3*t);
                float ridge=0.5+0.5*cos(fine);
                float wave=sin(groove);
                float3 bitangent=tilt(float3(-p.basis.xy*p.basis.w,p.basis.z),t);
                float3 ns=normalize(n+bitangent*(0.49*wave+0.28*sin(fine)));
                // Trace across the local strand heights towards the key
                // light. The next ridge can shade a trough at grazing angles.
                float across=dot(bitangent,light);
                float rise=saturate(dot(n,light));
                float shadow=0.0;
                [unroll] for(int stepIndex=1;stepIndex<=4;stepIndex++) {
                    float stepSize=float(stepIndex)*0.95;
                    float neighbor=0.5+0.5*cos(fine+stepSize*across);
                    shadow=max(shadow,neighbor-ridge-stepSize*rise*0.34);
                }
                float shading=saturate(0.74+0.33*cos(groove)-0.25*across*wave)*(1.0-0.65*shadow);
                float diffuse=saturate(dot(ns,light));
                float3 reflection=reflect(float3(0,0,1),ns);
                float key=pow(saturate(dot(reflection,light)),12.0);
                float strip=pow(saturate(1.0-abs(reflection.y-0.42)),9.0);
                float rim=pow(saturate(1.0+ns.z),3.0);
                float flux=pow(saturate(0.5+0.5*cos(3*u-4*t+groove)),10.0);
                float luster=(0.10+0.45*diffuse+0.55*rim+0.6*strip)*shading*(0.35+0.72*ridge);
                col=float3(0.018,0.032,0.052)+silver*luster*grain+key*0.83;
                col+=float3(0.24,0.66,1.0)*flux*ridge*ridge*0.49;
                float wire=pow(saturate(0.5+0.5*cos(13*h+0.36*sin(7*u+t))),96.0);
                col=lerp(col,copper*(0.45+0.52*diffuse+flux),wire);
            }
            if(pose!=0u){
                float3 sweep=normalize(float3(cos(2*t),sin(2*t),-0.3));
                float glow=pow(saturate(dot(n,sweep)),6.0);
                col+=glow*lerp(silver,copper,0.5+0.5*sin(t))*0.45;
            }
            uint3 rgb=1u+(uint3)(saturate(col)*253.0);
            return uint4(rgb,tag|128u|(n.z<0?64u:0u));
        }
        """;
}
