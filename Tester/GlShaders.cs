namespace ByteBridge;
// Native GLSL implementation of Flight, RGBA8UI with independent CPU tags.
internal sealed unsafe partial class GlFlight {
    const string Vertex="""
        #version 330 core
        uniform uint frame, workIterations, pose;
        uniform float clockPhase;
        const float Tau=6.28318530718;
        float saturate(float x){return clamp(x,0.,1.);}
        vec3 saturate(vec3 x){return clamp(x,0.,1.);}
        float seed(uint k) {
                    k=(k^(k>>16u))*0x7feb352du;
                    k=(k^(k>>15u))*0x846ca68bu;
                    return float((k^(k>>16u))&65535u)*(1.0/65536.0);
                }
                vec2 rot(vec2 p,float a) {
                    float s=sin(a), c=cos(a);
                    return vec2(c*p.x-s*p.y,s*p.x+c*p.y);
                }
                vec3 tilt(vec3 p,float t) {
                    p.yz=rot(p.yz,0.25+0.14*sin(t+0.35));
                    p.xy=rot(p.xy,pose==0u?-0.46+0.33*sin(t-0.4):t-0.46+0.33*sin(t-0.4));
                    return p;
                }
                out Data { vec3 normal; vec4 basis; flat uint mesh; vec3 fiber; } o;
        void main(){
         uint id=uint(gl_VertexID);o.normal=vec3(0);o.basis=vec4(0);o.mesh=0u;o.fiber=vec3(0);
            if(id<3u) {
                        gl_Position=vec4(id==1u?3.0:-1.0, id==2u?-3.0:1.0, 0.96, 1.0);
                        gl_Position.y=-gl_Position.y;return;
                    }
                    id-=3u;
                    uint cell=id/6u, i=id%6u;
                    uint dx=(i==1u || i==2u || i==4u) ? 1u : 0u;
                    uint dy=(i==2u || i==4u || i==5u) ? 1u : 0u;
                    float t=clockPhase;
                    float u,v,radius;
                    vec2 offset=vec2(0);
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
                        vec2 edge=2.0*vec2(dx,dy)-1.0;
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
                        o.fiber=vec3(edge,seed(k+127u));
                    }
                    vec2 radial=vec2(cos(u),sin(u));
                    vec2 tube=vec2(cos(v),sin(v));
                    vec3 normal=vec3(radial*tube.x,tube.y);
                    vec3 p=tilt(vec3(radial*0.575,0)+radius*normal,t);
                    o.normal=tilt(normal,t);
                    o.basis=vec4(radial,tube);
                    gl_Position=vec4((p.x+offset.x)*(9.0/16.0),p.y+offset.y,0.5+0.35*p.z,1.0);
                    if(pose!=0u){
                        float scale=float(pose&1023u)/1024.0;
                        vec2 shift=(vec2((pose>>10u)&1023u,(pose>>20u)&1023u)-512.0)/1024.0;
                        gl_Position.xy=gl_Position.xy*scale+shift*vec2(9.0/16.0,1.0);
                        gl_Position.z+=0.36*(0.875-scale);
                    }
                    gl_Position.y=-gl_Position.y;return;
                }
        """;
    const string Fragment="""
        #version 330 core
        uniform uint frame, workIterations, pose;
        uniform float clockPhase;
        const float Tau=6.28318530718;
        float saturate(float x){return clamp(x,0.,1.);}
        vec3 saturate(vec3 x){return clamp(x,0.,1.);}
        float seed(uint k) {
                    k=(k^(k>>16u))*0x7feb352du;
                    k=(k^(k>>15u))*0x846ca68bu;
                    return float((k^(k>>16u))&65535u)*(1.0/65536.0);
                }
                vec2 rot(vec2 p,float a) {
                    float s=sin(a), c=cos(a);
                    return vec2(c*p.x-s*p.y,s*p.x+c*p.y);
                }
                vec3 tilt(vec3 p,float t) {
                    p.yz=rot(p.yz,0.25+0.14*sin(t+0.35));
                    p.xy=rot(p.xy,pose==0u?-0.46+0.33*sin(t-0.4):t-0.46+0.33*sin(t-0.4));
                    return p;
                }
                in Data { vec3 normal; vec4 basis; flat uint mesh; vec3 fiber; } p;
        layout(location=0) out uvec4 color;
        void main(){
            uvec2 xy=uvec2(gl_FragCoord.xy);
                    uint code=xy.x*0x85ebca6bu ^ xy.y*0xc2b2ae35u ^ frame*0x9e3779b9u;
                    code^=code>>16u;
                    uint tag=(code>>24u)&63u;
                    if(p.mesh==0u){
                        color=uvec4(code&255u,(code>>8u)&255u,(code>>16u)&255u,tag);return;}
                    vec3 n=normalize(p.normal);
                    float t=clockPhase;
                    float u=atan(p.basis.y,p.basis.x), v=atan(p.basis.w,p.basis.z);
                    vec3 light=normalize(vec3(-0.45+0.16*cos(t),0.63,-0.76));
                    vec3 silver=vec3(0.58,0.79,1.0);
                    vec3 copper=vec3(1.0,0.55,0.18);
                    // Moving bronze and ice-blue rim lights track the flight through space.
                    vec3 col;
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
                        vec3 q=vec3(2*p.basis.xy,p.basis.z)+0.65*n;
                        vec3 energy=vec3(0);
                        for(uint j=0u;j<workIterations;j++) {
                            vec3 phase=sin(q.yzx*1.41+t+float(j)*0.033);
                            q=0.68*q+phase+0.35*cos(q.zxy*1.9-t);
                            energy+=phase*phase;
                        }
                        float grain=dot(energy,vec3(0.84,0.54,0.6))/float(workIterations);
                        float fine=144*h+2*sin(17*h+4*u-t)+0.85*sin(27*u+3*t);
                        float ridge=0.5+0.5*cos(fine);
                        float wave=sin(groove);
                        vec3 bitangent=tilt(vec3(-p.basis.xy*p.basis.w,p.basis.z),t);
                        vec3 ns=normalize(n+bitangent*(0.49*wave+0.28*sin(fine)));
                        // Trace across the local strand heights towards the key
                        // light. The next ridge can shade a trough at grazing angles.
                        float across=dot(bitangent,light);
                        float rise=saturate(dot(n,light));
                        float shadow=0.0;
                        for(int stepIndex=1;stepIndex<=4;stepIndex++) {
                            float stepSize=float(stepIndex)*0.95;
                            float neighbor=0.5+0.5*cos(fine+stepSize*across);
                            shadow=max(shadow,neighbor-ridge-stepSize*rise*0.34);
                        }
                        float shading=saturate(0.74+0.33*cos(groove)-0.25*across*wave)*(1.0-0.65*shadow);
                        float diffuse=saturate(dot(ns,light));
                        vec3 reflection=reflect(vec3(0,0,1),ns);
                        float key=pow(saturate(dot(reflection,light)),12.0);
                        float strip=pow(saturate(1.0-abs(reflection.y-0.42)),9.0);
                        float rim=pow(saturate(1.0+ns.z),3.0);
                        float flux=pow(saturate(0.5+0.5*cos(3*u-4*t+groove)),10.0);
                        float luster=(0.10+0.45*diffuse+0.55*rim+0.6*strip)*shading*(0.35+0.72*ridge);
                        col=vec3(0.018,0.032,0.052)+silver*luster*grain+key*0.83;
                        col+=vec3(0.24,0.66,1.0)*flux*ridge*ridge*0.49;
                        float wire=pow(saturate(0.5+0.5*cos(13*h+0.36*sin(7*u+t))),96.0);
                        col=mix(col,copper*(0.45+0.52*diffuse+flux),wire);
                    }
                    if(pose!=0u){
                        vec3 sweep=normalize(vec3(cos(2*t),sin(2*t),-0.3));
                        float glow=pow(saturate(dot(n,sweep)),6.0);
                        col+=glow*mix(silver,copper,0.5+0.5*sin(t))*0.45;
                    }
                    uvec3 rgb=1u+uvec3(saturate(col)*253.0);
                    color=uvec4(rgb,tag|128u|(n.z<0?64u:0u));
                }
        """;
}
