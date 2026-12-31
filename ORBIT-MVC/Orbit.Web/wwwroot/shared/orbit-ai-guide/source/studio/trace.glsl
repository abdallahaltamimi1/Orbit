// Light and materials of the photo studio: a path tracer that runs on the graphics card.
struct Light{vec3 c,u,v,e;};                                         // centre, half sides, brightness
const int NL=5;
Light light(int i){
  if(i==0)return Light(vec3(-3.3,4.1,3.1),vec3(1.05,0.,1.12),vec3(-.62,1.18,.58),vec3(12.5,12.2,11.7));
  if(i==1)return Light(vec3(4.0,2.3,2.2),vec3(.26,0.,-.47),vec3(0.,1.7,0.),vec3(6.4,6.9,7.));
  if(i==2)return Light(vec3(2.9,3.1,-2.3),vec3(.45,0.,.55),vec3(0.,1.35,0.),vec3(12.,14.6,14.2));
  if(i==3)return Light(vec3(-3.3,2.0,-1.9),vec3(-.30,0.,.52),vec3(0.,1.5,0.),vec3(7.,9.2,9.));
  return Light(vec3(0.,5.4,.6),vec3(1.7,0.,0.),vec3(0.,0.,1.1),vec3(5.2,5.3,5.2));
}
uvec4 st;
uint rot(uint x,int k){return(x<<k)|(x>>(32-k));}
float rnd(){st=st*1664525u+1013904223u;st.x+=st.y*st.w;st.y+=st.z*st.x;st.z+=st.x*st.y;st.w+=st.y*st.z;st^=st>>16u;st.x+=st.y*st.w;st.y+=st.z*st.x;st.z+=st.x*st.y;st.w+=st.y*st.z;return float(st.x>>8u)/16777216.;}
vec3 normalAt(vec3 p,float e){vec2 k=vec2(1.,-1.);return normalize(k.xyy*map(p+k.xyy*e).x+k.yyx*map(p+k.yyx*e).x+k.yxy*map(p+k.yxy*e).x+k.xxx*map(p+k.xxx*e).x);}
bool march(vec3 o,vec3 d,float tMax,out float t,out int m){
  t=.0;for(int i=0;i<170;i++){vec2 h=map(o+d*t);if(h.x<.00025+.00006*t){m=int(h.y+.5);return true;}t+=h.x*.92;if(t>tMax)return false;}m=int(map(o+d*t).y+.5);return t<tMax;
}
float hitLight(vec3 o,vec3 d,out int which){
  float best=1e9;which=-1;
  for(int i=0;i<NL;i++){Light l=light(i);vec3 n=normalize(cross(l.u,l.v));float k=dot(n,d);if(abs(k)<1e-4)continue;float t=dot(l.c-o,n)/k;if(t<.001||t>best)continue;vec3 q=o+d*t-l.c;float a=dot(q,l.u)/dot(l.u,l.u),b=dot(q,l.v)/dot(l.v,l.v);
    vec2 e=abs(vec2(a,b));if(max(e.x,e.y)<1.){best=t;which=i;}}
  return best;
}
mat3 frame(vec3 n){vec3 u=normalize(abs(n.y)<.9?cross(n,vec3(0.,1.,0.)):cross(n,vec3(1.,0.,0.)));return mat3(u,cross(n,u),n);}
vec3 cosine(vec3 n){float a=6.2831853*rnd(),r=sqrt(rnd());return normalize(frame(n)*vec3(r*cos(a),r*sin(a),sqrt(max(0.,1.-r*r))));}
vec3 ggx(vec3 n,float rough){float a=rough*rough,u=rnd(),v=6.2831853*rnd(),c=sqrt((1.-u)/(1.+(a*a-1.)*u)),s=sqrt(max(0.,1.-c*c));return normalize(frame(n)*vec3(s*cos(v),s*sin(v),c));}
/* What the display shows. q: a point on the glass, seen from the head. */
vec3 display(vec3 q){
  vec3 c=vec3(0.);
  for(int i=0;i<2;i++){
    vec2 p=q.xy-vec2(i==0?-.128:.128,.008);
    float d=rbox2(p,vec2(.037,.060),.037);
    d=max(d,-(length(p-vec2(0.,-.128))-.081));                       // a smile raises the lower lid a little
    float dots=.86+.14*smoothstep(-.2,.6,sin(p.x*1050.)*sin(p.y*1050.));
    vec3 tone=mix(vec3(.10,.86,.78),vec3(.55,1.,.95),smoothstep(-.06,.06,p.y));
    c+=tone*4.6*smoothstep(.0016,-.0016,d)*dots+vec3(.03,.42,.38)*.32*exp(-max(d,0.)*42.);
  }
  return c;
}
vec3 backdrop(vec3 d){return vec3(.26,.31,.315)*(.55+.45*smoothstep(-.2,.9,d.y));}
vec3 direct(vec3 p,vec3 n){                                           // light that a dull surface gets from the lamps
  vec3 sum=vec3(0.);float w=float(NL);int i=min(NL-1,int(rnd()*w));Light l=light(i);
  vec3 q=l.c+l.u*(2.*rnd()-1.)+l.v*(2.*rnd()-1.)-p;float r2=dot(q,q),r=sqrt(r2);vec3 d=q/r,ln=normalize(cross(l.u,l.v));float c=dot(n,d);if(c<=0.)return sum;
  if(dot(ln,vec3(0.,1.,0.)-l.c)*dot(ln,-d)<=0.)return sum;               // a lamp shines only to the front
  float t;int m;if(march(p+n*.002,d,min(r-.01,7.),t,m))return sum;
  return l.e*w*c*abs(dot(ln,d))*4.*length(cross(l.u,l.v))/(3.14159*r2);
}
vec3 radiance(vec3 o,vec3 d){
  vec3 L=vec3(0.),T=vec3(1.);bool seeLamps=false,onGlass=false;
  for(int b=0;b<7;b++){
    float t;int m;bool hit=march(o,d,14.,t,m);int w;float tl=hitLight(o,d,w);
    if(w>=0&&(!hit||tl<t)){if(b==0){o+=d*(tl+.001);continue;}if(seeLamps&&!(onGlass&&w==0))L+=T*light(w).e;break;}   // the window lamp has no reflection in the face: it looked like an eyebrow
    if(!hit){L+=T*backdrop(d);break;}
    vec3 p=o+d*t,n=normalAt(p,.0004);if(dot(n,d)>0.)n=-n;
    vec3 albedo;float rough=.1,f0=.04;bool metal=false;vec3 tint=vec3(1.);
    if(m==FLOOR){albedo=vec3(.20,.352,.354);rough=.24;f0=.03;}
    else if(m==CERAMIC){albedo=vec3(.845,.858,.852);rough=.115;f0=.045;}
    else if(m==SATIN){albedo=vec3(.70,.74,.738);rough=.40;f0=.045;}
    else if(m==PAD){albedo=vec3(.36,.43,.435);rough=.5;f0=.035;}
    else if(m==METAL){metal=true;tint=vec3(.72,.755,.76);rough=.27;}
    else if(m==TEAL){metal=true;tint=vec3(.045,.50,.47);rough=.24;}
    else if(m==GLASS){albedo=vec3(.004,.007,.008);rough=.03;f0=.045;
      vec3 q=uHead*(p-HEAD),r=uHead*refract(d,n,1./1.5);L+=T*display(q+r*(.012/max(.2,-r.z)));}
    else if(m==DARK){albedo=vec3(.028,.034,.037);rough=.42;f0=.04;}
    else {L+=T*vec3(.16,1.35,1.2)*2.4;albedo=vec3(.3,.8,.75);rough=.06;}
    onGlass=m==GLASS;
    vec3 h=ggx(n,rough),v=-d;float c=clamp(dot(v,h),0.,1.);
    if(metal){vec3 F=tint+(1.-tint)*pow(1.-c,5.);vec3 r=reflect(d,h);if(dot(r,n)<=0.)break;T*=F;o=p+n*.0015;d=r;seeLamps=true;}
    else{
      float F=f0+(1.-f0)*pow(1.-c,5.);if(m==FLOOR)F*=smoothstep(3.2,.4,length(p.xz));
      float pick=clamp(F,.12,.9);
      if(rnd()<pick){vec3 r=reflect(d,h);if(dot(r,n)<=0.)break;T*=F/pick;o=p+n*.0015;d=r;seeLamps=true;}
      else{T*=albedo*(1.-F)/(1.-pick);L+=T*direct(p,n);o=p+n*.0015;d=cosine(n);seeLamps=false;}
    }
    if(b>2){float k=min(.95,max(T.r,max(T.g,T.b)));if(rnd()>k)break;T/=k;}
  }
  return min(L,vec3(12.));
}
uniform vec2 uSize;uniform int uFrame;uniform vec3 uEye,uAim;uniform float uFov;
out vec4 result;
void main(){
  st=uvec4(uvec2(gl_FragCoord.xy),uint(uFrame),uint(uFrame)*7919u+17u);rnd();rnd();
  vec2 j=vec2(rnd()+rnd(),rnd()+rnd())-1.;                             // a soft pixel filter
  vec2 s=(gl_FragCoord.xy+j*.62-.5*uSize)/uSize.y*2.*tan(uFov*.5);
  vec3 f=normalize(uAim-uEye),x=normalize(cross(f,vec3(0.,1.,0.))),y=cross(x,f);
  vec3 d=normalize(f+x*s.x+y*s.y);float far=dot(uAim-uEye,f)/dot(d,f);vec3 focus=uEye+d*far;
  float a=6.2831853*rnd(),r=.012*sqrt(rnd());vec3 o=uEye+(x*cos(a)+y*sin(a))*r;
  result=vec4(radiance(o,normalize(focus-o)),1.);
}
