// The ORBIT robot as distance formulas, for photographs (photo.mjs). The live robot in ../robot.js has the same measures: change both together.
#define CERAMIC 1
#define METAL 2
#define TEAL 3
#define GLASS 4
#define DARK 5
#define LAMP 6
#define FLOOR 0
#define PAD 7
#define SATIN 8
uniform mat3 uHead;            // head turn (world -> head)
uniform vec3 uElbow[2], uWrist[2];
uniform mat3 uHand[2];         // world -> hand; y along the fingers, +z out of the palm
uniform float uCurl[2];

float sm(float a,float b,float k){float h=max(k-abs(a-b),0.)/k;return min(a,b)-h*h*k*.25;}
float sM(float a,float b,float k){return -sm(-a,-b,k);}
float cap(vec3 p,vec3 a,vec3 b,float ra,float rb){vec3 pa=p-a,ba=b-a;float h=clamp(dot(pa,ba)/dot(ba,ba),0.,1.);return length(pa-ba*h)-mix(ra,rb,h);}
float rcone(vec3 p,float r1,float r2,float h){vec2 q=vec2(length(p.xz),p.y);float b=(r1-r2)/h,a=sqrt(1.-b*b),k=dot(q,vec2(-b,a));if(k<0.)return length(q)-r1;if(k>a*h)return length(q-vec2(0.,h))-r2;return dot(q,vec2(a,b))-r1;}
float rbox(vec3 p,vec3 b,float r){vec3 q=abs(p)-b+r;return length(max(q,0.))+min(max(q.x,max(q.y,q.z)),0.)-r;}
float rbox2(vec2 p,vec2 b,float r){vec2 q=abs(p)-b+r;return length(max(q,0.))+min(max(q.x,q.y),0.)-r;}
float ell(vec3 p,vec3 r){float k0=length(p/r),k1=length(p/(r*r));return k0*(k0-1.)/k1;}
/* a disc with round edges, axis y */
float disc(vec3 p,float r,float h,float e){vec2 d=vec2(length(p.xz)-r+e,abs(p.y)-h+e);return min(max(d.x,d.y),0.)+length(max(d,0.))-e;}
float ringY(vec3 p,float R,float r){return length(vec2(length(p.xz)-R,p.y))-r;}
float seg(vec3 p,vec3 a,vec3 b,float r){vec3 pa=p-a,ba=b-a;return length(pa-ba*clamp(dot(pa,ba)/dot(ba,ba),0.,1.))-r;}

vec2 U(vec2 a,float d,int m){return d<a.x?vec2(d,float(m)):a;}

const vec3 HEAD=vec3(0.,1.690,.025);
const vec3 SEAM_N=normalize(vec3(.36,1.,.30));       // the seam lies in the angle of ORBIT's mark
const vec3 SEAM_C=vec3(0.,.86,0.);

float torsoShape(vec3 p){vec3 q=p-vec3(0.,.50,0.);q.z/=.88;return rcone(q,.285,.392,.435)*.92;}
float headShape(vec3 q){return mix(rbox(q,vec3(.425,.302,.335),.255),ell(q,vec3(.452,.328,.362)),.45);}
float faceArea(vec2 q){return rbox2(q-vec2(0.,-.004),vec2(.338,.208),.165);}

vec2 mapHead(vec3 p){
  vec3 q=uHead*(p-HEAD);
  float bound=length(q)-.62;if(bound>.12)return vec2(bound,1.);
  float h=headShape(q),f=faceArea(q.xy);
  float front=max(f-.012,-q.z);
  float shell=sM(h,-front,.012);
  float shut=abs(q.z+.075);                                       // the fine line where the two halves of the shell meet
  shell=sM(shell,-max(shut-.0022,-(h+.012)),.004);
  vec2 r=vec2(shell,float(CERAMIC));
  if(q.z>0.){
    r=U(r,sM(h+.0065,f+.002,.022),GLASS);
    r=U(r,length(vec2(f-.0075,h+.002))-.0066,METAL);
  }
  r=U(r,h+.02,DARK);
  // the hearing: a metal disc on each side with a teal ring
  vec3 e=vec3(abs(q.x)-.432,q.y+.005,q.z+.0);vec3 s=e.yxz;
  float ear=disc(s,.098,.026,.013);ear=sM(ear,-(disc(s-vec3(0.,.031,0.),.074,.012,.005)),.004);
  r=U(r,ear,METAL);
  r=U(r,disc(s-vec3(0.,.012,0.),.066,.012,.006),CERAMIC);
  r=U(r,ringY(s-vec3(0.,.020,0.),.0705,.0042),TEAL);
  return r;
}

vec2 mapBody(vec3 p){
  float bound=length((p-vec3(0.,.72,0.))/vec3(1.,1.6,1.))-.56;if(bound>.2)return vec2(bound*.8,1.);
  float t=torsoShape(p),s=dot(p-SEAM_C,SEAM_N);
  float shell=sM(t,-(abs(s)-.0165),.007);                          // the groove for the band
  // where the arms sit, the shell is pressed in
  vec3 sh=vec3(abs(p.x)-.462,p.y-1.015,p.z);
  shell=sM(shell,-(length(sh)-.119),.018);
  shell=sM(shell,p.y-1.300,.025);                                 // the opening for the neck
  shell=sM(shell,.200-p.y,.03);
  vec2 r=vec2(shell,s>0.?float(CERAMIC):float(SATIN));
  r=U(r,max(t+.0035,abs(s)-.0125),TEAL);
  r=U(r,max(t+.013,max(.208-p.y,p.y-1.29)),DARK);
  // the light that travels along the band
  vec3 b=p-uBead;
  r=U(r,length(b)-.030,LAMP);
  r=U(r,length(vec2(length(b-uBeadN*dot(b,uBeadN))-.0385,dot(b,uBeadN)-.004))-.0075,METAL);
  // neck: a collar of metal and a dark joint
  r=U(r,disc(p-vec3(0.,1.296,0.),.176,.017,.010),METAL);
  float neck=length(p.xz)-(.112+.0025*cos((p.y-1.3)*260.));
  r=U(r,max(neck,abs(p.y-1.345)-.065)*.7,DARK);
  r=U(r,disc(p-vec3(0.,1.366,0.),.142,.014,.009),METAL);
  // foot
  r=U(r,disc(p-vec3(0.,.196,0.),.215,.012,.008),METAL);
  r=U(r,disc(p-vec3(0.,.16,0.),.185,.05,.01),DARK);
  float foot=disc(p-vec3(0.,.083,0.),.365,.058,.052);
  r=U(r,foot,CERAMIC);
  r=U(r,disc(p-vec3(0.,.018,0.),.335,.018,.008),DARK);
  r=U(r,ringY(p-vec3(0.,.1405,0.),.262,.005),TEAL);
  return r;
}

vec2 finger(vec2 r,vec3 q,vec3 base,vec3 dir,float curl,vec3 len,float rad){
  vec3 side=normalize(cross(dir,vec3(0.,0.,1.))),n=vec3(0.,0.,1.);
  vec3 a=base;float ang=curl*.55;
  for(int i=0;i<3;i++){
    vec3 d=dir*cos(ang)+n*sin(ang);vec3 b=a+d*len[i];
    float k=1.-.11*float(i);
    r=U(r,seg(q,a,a,rad*k*.93),DARK);
    float shell=cap(q,a+d*.009,b-d*.007,rad*k*1.04,rad*k*.95);
    float pad=dot(q-a,n*cos(ang)-dir*sin(ang))-rad*.42;             // the soft inner side
    r=U(r,sM(shell,pad,.004),CERAMIC);
    r=U(r,max(shell+.0015,-pad-.002),PAD);
    a=b;ang+=curl*(i==0?.95:.75);
  }
  return r;
}
vec2 mapArm(vec3 p,int i){
  float sx=i==0?-1.:1.;vec3 S=vec3(sx*.468,1.015,0.),E=uElbow[i],W=uWrist[i];
  vec3 mid=(S+E+W)/3.;float bound=length(p-mid)-.52;if(bound>.12)return vec2(bound,1.);
  vec2 r=vec2(length(p-S)-.088,float(DARK));
  // shoulder: a ceramic ball with a metal pivot
  float ball=length(p-S)-.104;r=U(r,sM(ball,abs(p.x-S.x+sx*.03)*-1.+.0035,.004),CERAMIC);
  vec3 sp=p-S-vec3(sx*.0975,0.,0.);r=U(r,disc(sp.yxz,.047,.012,.006),METAL);r=U(r,length(vec2(length(sp.yz)-.034,abs(sp.x)-.0115))-.003,TEAL);
  vec3 u=normalize(E-S),f=normalize(W-E),ax=normalize(cross(u,f));
  // upper arm: ceramic over a metal core
  r=U(r,seg(p,S,E,.040),METAL);
  float up=cap(p,S+u*.13,E-u*.108,.074,.064);
  r=U(r,sM(sM(up,-(dot(p-S,u)-.107),.014),dot(p-E,u)+.076,.014),CERAMIC);
  // elbow: a drum with two caps
  vec3 e=p-E;float al=dot(e,ax);vec3 er=e-ax*al;vec3 eq=vec3(length(er),al,0.);
  r=U(r,disc(eq,.066,.056,.008),DARK);
  r=U(r,disc(vec3(eq.x,abs(al)-.056,0.),.055,.0085,.005),METAL);
  r=U(r,length(vec2(eq.x-.040,abs(al)-.0645))-.0032,TEAL);
  // forearm
  r=U(r,seg(p,E,W,.034),METAL);
  float L=length(W-E);float fa=cap(p,E+f*.128,W-f*.075,.062,.072);
  r=U(r,sM(sM(fa,-(dot(p-E,f)-.084),.014),dot(p-W,f)+.048,.014),CERAMIC);
  vec3 w=p-(W-f*.040);float wl=dot(w,f);r=U(r,disc(vec3(length(w-f*wl),wl,0.),.0590,.0075,.004),TEAL);
  r=U(r,length(p-W)-.041,DARK);
  // hand
  const float big=1.2;vec3 q=uHand[i]*(p-W)/big;float hb=length(q-vec3(0.,.12,0.))-.17;if(hb>.06){return U(r,hb*big,CERAMIC);}vec2 keep=r;r=vec2(1e3,0.);
  q.x*=sx;                                                          // thumbs point to the body or away together
  float palm=rbox(q-vec3(0.,.078,-.002),vec3(.052,.050,.0215),.0205);
  palm=sm(palm,rbox(q-vec3(0.,.03,-.002),vec3(.034,.022,.018),.017),.03);
  r=U(r,sM(palm,q.z-.009,.005),CERAMIC);
  r=U(r,max(palm+.0015,-(q.z-.006)),PAD);
  float c=uCurl[i];
  r=finger(r,q,vec3(-.0355,.133,0.),normalize(vec3(-.11,1.,0.)),c*.9,vec3(.048,.037,.030),.0186);
  r=finger(r,q,vec3(0.,.138,0.),vec3(0.,1.,0.),c,vec3(.053,.040,.031),.0190);
  r=finger(r,q,vec3(.0355,.132,0.),normalize(vec3(.12,1.,0.)),c*1.15,vec3(.045,.034,.028),.0180);
  r=finger(r,q,vec3(-.047,.050,.004),normalize(vec3(-.62,.74,.26)),c*.55,vec3(.041,.034,.027),.0192);
  r.x*=big;return r.x<keep.x?r:keep;
}

vec2 mapStage(vec3 p){                                              // a floor that bends up into a wall
  float d=p.y,wall=p.z+4.2,R=2.2;vec2 q=vec2(d,wall);
  float cyc=(q.x<R&&q.y<R)?R-length(vec2(R)-q):min(q.x,q.y);
  return vec2(cyc,float(FLOOR));
}
vec2 map(vec3 p){
  vec2 r=mapStage(p);
  float b=length((p-vec3(0.,1.05,0.))/vec3(1.,1.15,1.))-1.12;
  if(b>.15){return b*.85<r.x?vec2(b*.85,1.):r;}
  vec2 a=mapBody(p);if(a.x<r.x)r=a;
  a=mapHead(p);if(a.x<r.x)r=a;
  a=mapArm(p,0);if(a.x<r.x)r=a;
  a=mapArm(p,1);if(a.x<r.x)r=a;
  return r;
}
