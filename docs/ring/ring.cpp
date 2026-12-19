#include<bits/stdc++.h>
using namespace std;
struct C{float r,g,b;C operator*(float f)const{return {r*f,g*f,b*f};} C operator+(C c)const{return {r+c.r,g+c.g,b+c.b};}};
const float pi=acos(-1),T=2*pi;
int W,H;float F;vector<C>rgb;vector<float>Z;vector<unsigned char>out;
struct V{float x,y,z;};
float s1,c1,s2,c2;
V project(float x,float y,float z){
 float d=y*s1+z*c1,b=y*c1-z*s1,k=F*7/(7-d);
 return {W*.5f+(x*c2-b*s2)*k,H*.5f+(b*c2+x*s2)*k,d};
}
void dot(V p,float size,C color){
 int x=p.x,y=p.y,rr=ceil(size);
 if(x<=rr||x>=W-rr||y<=rr||y>=H-rr)return;
 for(int j=y-rr;j<=y+rr;j++)for(int i=x-rr;i<=x+rr;i++){
 float a=size+.42f-hypotf(i+.5f-p.x,j+.5f-p.y);if(a<=0)continue;
 int k=i+j*W;if(p.z<Z[k]-.001)continue;
 Z[k]=p.z;a=min(1.f,a);rgb[k]=rgb[k]*(1-a)+color*a;
 }}
int main(int argc,char**argv){
 W=atoi(argv[1]);H=W*9/16;F=H*.28f;int n=W*H;bool day=atoi(argv[2]);int N=atoi(argv[3]);
 rgb.resize(n);out.resize(3*n);Z.resize(n);
 vector<float> co(7500),si(co.size());
 for(int i=0;i<co.size();i++){co[i]=cos(T*i/co.size());si[i]=sin(T*i/co.size());}
 for(int frame=0;frame<N;frame++){
 float t=T*frame/N;mt19937 g(8);auto rnd=[&](){return float(g())/4294967296.;};
 float a=.49+.34*sin(t+.35),b=-.46+.33*sin(t-.4);
 s1=sin(a);c1=cos(a);s2=sin(b);c2=cos(b);fill(Z.begin(),Z.end(),-20);
 for(int j=0;j<H;j++)for(int i=0;i<W;i++){
 float u=(i-W*.48)/H,v=float(j)/H-.47,f=expf(-4*(u*u+v*v));
 rgb[j*W+i]=day?C{251,251,249}+C{-27,-25,-22}*f:C{9,9,10}+C{8,16,24}*f;
 }
 for(int i=0;i<2600;i++){
 float x=fmod(rnd()+t/T,1.),y=.5-.22*sin((x-.5)*5.8)+(rnd()-.5)*(.24+.54*rnd()),r=pow(rnd(),4);
 float l=.5+.3*sin(t*2+i);
 dot({x*W,y*H,float(-4+r)},(.35+r*1.1)*W/1080,day?(i%9==0?C{177,112,54}:C{68,71,74}):C{142,195,245}*l);
 }
 for(int k=0;k<730;k++){
 float h=rnd()*T,phase=rnd()*T,th=rnd(),det=rnd(),seed=rnd(),lift=pow(th,9)*.055;
 bool flare=k%47==0,hot=k%57==0,loose=k>=620;
 int stride=loose?12:2;
 float radius=.39+.044*seed+lift+(loose?.22*pow(det,3):0);
 for(int j=k%stride;j<co.size();j+=stride){
 float u=T*j/co.size(),wave=5*u-2*t+h,theta=h+2*u-t+.27*sin(wave)+.08*sin(9*u+phase+t);
 float R=radius+.013*sin(9*u+phase+t)+.008*sin(19*u+phase-t)+.014*cos(6*theta-13*u+t);
 float cp=cos(theta),sp=sin(theta),q=1+cp*R;
 V p=project(co[j]*q,si[j]*q,sp*R);
 float nz=si[j]*cp*s1+sp*c1;
 if(nz<-.26&&!loose)continue;
 float light=clamp(.65f*nz-.62f*(si[j]*cp*c1-sp*s1)-.36f*co[j]*cp,0.f,1.f);
 float shine=pow(light,9),rim=pow(1-max(0.f,nz),3),pulse=pow(.5+.5*cos(3*u-4*t+phase),12);
 float band=.5+.5*cos(6*h-1.6*sin(3*u-t)+.43*sin(8*u+t));
 float L=(.24+.81*seed)*(.21+.55*light+.75*shine+.5*rim)*(.26+.9*band);
 C col=day?C{29,30,32}+C{140,142,146}*L:C{10,16,24}+C{136,185,229}*L;
 if(hot)col=C{255,174,78}*(.5+.7*pulse+.28*nz);
 else if(flare)col=(day?C{222,122,36}:C{83,181,255})*(.6+.7*pulse+.18*nz);
 else if(seed>.91) col=col+C{187,207,222}*(pulse*.95);
 if(loose)col=day?C{48,44,40}*(.7+det):col*(.8+1.5*pulse);
 dot(p,(loose?.8+seed*.5:flare||hot?.88:.67)*W/1080,col);
 }}
 for(int i=0;i<n;i++){auto c=rgb[i];out[3*i]=clamp(c.r,0.f,255.f);out[3*i+1]=clamp(c.g,0.f,255.f);out[3*i+2]=clamp(c.b,0.f,255.f);}
 fwrite(out.data(),1,3*n,stdout);
 }}
