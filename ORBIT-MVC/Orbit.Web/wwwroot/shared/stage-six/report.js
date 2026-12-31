// Rendering only. Hosts supply localized strings and handle changes.
export function el(tag, cls, ...children) {
  const node = document.createElement(tag);
  if (cls) node.className = cls;
  node.append(...children.filter(x => x != null));
  return node;
}
export const box = (...children) => el('section','o-card o6-card',...children);
export const title = text => el('h2','',text);
export function button(label, click, primary=false) {
  const b = el('button',primary?'o-btn o6-primary':'o-btn secondary',label);
  b.type='button'; b.onclick=click; return b;
}
export function field(label, control) { return el('label','o6-field',label,control); }
// key: hosts keep a details with the same key open when they draw it again.
export function details(label, ...body) { return el('details','o6-card',el('summary','',label),...body); }
export const keep = (node,key) => { node.dataset.keep=key; return node; };
export const focusKey = (node,key) => { node.dataset.focus=key; return node; };
export function link(label,url) {
  try { const u=new URL(url,location.origin); if(url && u.origin===location.origin) {
    const a=el('a','',label); a.href=u.href; return a;
  }} catch {}
  return el('span','',label);
}
const svg=(name,attrs)=>{const e=document.createElementNS('http://www.w3.org/2000/svg',name); for(const [k,v] of Object.entries(attrs)) e.setAttribute(k,v);return e;};
// The small "i" beside a title: definitions, notes and exact numbers. It opens with the keyboard too, and Escape or a click elsewhere closes it.
export function info(label,...body) {
  const sum=el('summary','',glyph('M12 11v5m0-8h.01M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z'));sum.setAttribute('aria-label',label);sum.title=label;
  const box=el('details','o6-info',sum,el('div','',...body));
  box.onkeydown=e=>{if(e.key==='Escape'&&box.open){e.stopPropagation();box.open=false;sum.focus();}};
  return box;
}
document.addEventListener('pointerdown',e=>{for(const open of document.querySelectorAll('.o6-info[open]')) if(!open.contains(e.target)) open.open=false;});
function glyph(path) { const art=svg('svg',{viewBox:'0 0 24 24','aria-hidden':'true'});art.append(svg('path',{d:path}));return art; }
const files={PDF:'M14 3H6v18h12V7ZM14 3v4h4M9 17c3-2 4-6 3-8-1 3 1 6 4 6-3-.5-5 .5-7 2Z',Excel:'M14 3H6v18h12V7ZM14 3v4h4M9 11h6v6H9ZM12 11v6M9 14h6'};
// PDF is red and Excel is blue on every page of ORBIT (.o-file in orbit-ui.css).
export const fileButton=(name,click)=>{const b=button('',click);b.append(glyph(files[name]),name);b.className='o-btn secondary o6-file o-file '+(name==='PDF'?'pdf':'excel');return b;};
const value=(v,k)=>v==null?'—':k==='Percent'?v+'%':String(v);
// The code decides the colour, never the text. No red: a report shows a state, not a judgement of a person.
const good=['Active','Enrolled','Approved','Published','Submitted','Completed','Accepted','Paid','Succeeded','Captured'], wait=['Pending','Late','Missing','Scheduled','Upcoming','Expiring','PastDue'];
const status=(text,code)=>text==null?'—':el('span','o-badge'+(good.includes(code)?' success':wait.includes(code)?' warning':''),text);
export function comparison(f,t) {
  return f.previous==null?null:el('small','o6-previous',t.Previous,' · ',value(f.previous,f.kind));
}
// One small drawing per kind of figure: a percentage, work that was handed in, or a number.
function mark(f) {
  const paths=f.kind==='Percent'?'M6.5 17.5l11-11M7.5 9.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4ZM16.5 18.5a2 2 0 1 0 0-4 2 2 0 0 0 0 4Z'
    :['classes','students','teachers','schools','active','accounts','users'].includes(f.key)?'M15.5 20v-1.5a4 4 0 0 0-4-4h-4a4 4 0 0 0-4 4V20M9.5 11a3.3 3.3 0 1 0 0-6.6 3.3 3.3 0 0 0 0 6.6ZM20.5 20v-1.5a4 4 0 0 0-3-3.8M15.5 4.6a3.3 3.3 0 0 1 0 6.2'
    :['submitted','completed','succeeded','accepted'].includes(f.key)?'M20 12a8 8 0 1 1-16 0 8 8 0 0 1 16 0ZM8.5 12l2.5 2.5 4.5-5':'M8 5H6v15h12V5h-2M9 3.5h6v3H9ZM9 11h6M9 15h4';
  const art=svg('svg',{viewBox:'0 0 24 24'});art.append(svg('path',{d:paths}));
  const holder=el('span','o6-mark',art);holder.setAttribute('aria-hidden','true');return holder;
}
export function kpi(f,t) {
  return el('article','o-card o-kpi o6-kpi',t.analytics?.mark(f) ?? mark(f),el('div','',el('h3','',f.label),el('strong','',value(f.value,f.kind)),comparison(f,t)));
}
export function filters(list,t,change) {
  const wrap=el('div','o6-filters');
  for(const f of list) {
    if(f.type==='DateRange'||f.type==='Search') {
      for(const key of [f.name]) {
        const input=el('input'); input.type=f.type==='Search'?'search':'date';
        input.value=f[key]??(key===f.name?f.value:'')??'';
        input.onchange=()=>{if(input.type!=='date'||!input.value||input.value>='1900')change(key,input.value);}; focusKey(input,'filter:'+key); wrap.append(field(t[key]??t[f.type],input));
      }
      continue;
    }
    // A report always has one year, so there is no "all" to go back to.
    const s=focusKey(el('select'),'filter:'+f.name); if(f.type!=='Year'||!f.value) s.add(new Option(f.required?t.ChooseStudent:t.All,''));
    for(const o of f.options??[]) s.add(new Option(o.label,o.value));
    // Nothing to choose until the choice above it is made.
    s.disabled=!!f.dependsOn&&!f.options?.length;
    s.value=f.value??''; s.required=!!f.required; s.onchange=()=>change(f.name,s.value);
    if (t.analytics && f.type === 'School' && window.OrbitCombo) {
      s.id = 'ar-school';
      s.dataset.oComboAll = '';
      s.dataset.oComboEmpty = t.Empty;
      const label = el('label', '', t.School);
      label.htmlFor = s.id;
      const group = el('div', 'o6-field ar-school', label, s);
      window.OrbitCombo.enhance(s);
      focusKey(group.querySelector('input'),s.dataset.focus);
      delete s.dataset.focus;
      wrap.append(group);
      continue;
    }
    const group=field(t[f.type],s);
    // A long list gets a box to narrow it. It stands above the list, so the lists of the row stay on one line.
    if(['Student','School'].includes(f.type)&&f.options?.length>12) {
      const q=el('input'); q.type='search'; q.placeholder=t.Find; q.setAttribute('aria-label',t.Find+' · '+t[f.type]);
      q.oninput=()=>{for(const opt of s.options) opt.hidden=!!opt.value&&!opt.text.toLocaleLowerCase().includes(q.value.trim().toLocaleLowerCase());};
      wrap.append(el('div','o6-field',q,group));
    } else wrap.append(group);
  }
  return wrap;
}
export function table(headers,rows) {
  const tab=el('table','o-table'), head=el('tr'), body=el('tbody');
  for(const h of headers){const th=el('th','',h); th.scope='col'; if(h.dataset?.sorted) th.setAttribute('aria-sort',h.dataset.sorted); head.append(th);}
  for(const row of rows) body.append(el('tr','',...row.map(x=>el('td','',x))));
  tab.append(el('thead','',head),body);
  const wrap=el('div','o6-scroll',tab); wrap.tabIndex=0; return wrap;
}
export function detailedTable(v,t,act,more=[]) {
  const headers=v.columns.map(c=>{
    if(!c.sortable) return c.label;
    const b=focusKey(button(c.label+(v.sort===c.key?(v.direction==='desc'?' ↓':' ↑'):''),()=>act('sort',c.key)),'sort:'+c.key);
    if(v.sort===c.key) b.dataset.sorted=v.direction==='desc'?'descending':'ascending';
    return b;
  });
  const rows=v.rows.map(r=>v.columns.map((c,i)=>{
    const a=r.values; let text=value(a[c.key],c.kind);
    if(a[c.key]!=null&&c.countColumn&&c.totalColumn) text+=' ('+value(a[c.countColumn])+' / '+value(a[c.totalColumn])+')';
    return i===0&&r.url?link(text,r.url):c.kind==='Status'?status(a[c.key],a[c.key+'Code']):text;
  }));
  const prev=focusKey(button(t.Back,()=>act('page',v.page-1)),'page:back'),next=focusKey(button(t.Next,()=>act('page',v.page+1)),'page:next');
  prev.disabled=v.page<=1; next.disabled=v.page*v.pageSize>=v.totalRows;
  const recordsTable = table(headers,rows);
  if (t.analytics) {
    const data = recordsTable.querySelector('table');
    data.setAttribute('aria-label',v.title);
    for (const row of data.tBodies[0].rows) {
      v.columns.forEach((column,i) => {
        if (['Number','Percent','Date'].includes(column.kind)) row.cells[i].classList.add('ar-number');
      });
    }
  }
  const body=[recordsTable,v.totalRows>v.pageSize||v.page>1?el('div','o6-actions',prev,el('span','',t.Page+' '+v.page),next):null].filter(Boolean);
  const find=v.filters.find(f=>f.type==='Search');
  if(find) body.unshift(filters([find],t,(key,val)=>act('filter',{key,value:val})),find.value?el('small','',t.SearchNote):null);
  // The table is the report itself for a list of people or of records, or without a chart. Under a statistical report it opens on request.
  if(isList(v)) return box(title(t.Records+' · '+v.totalRows),...body);
  const records=keep(details(t.Details+' · '+v.totalRows,...more,...body),'rows');
  records.open=!!find?.value;
  return records;
}
const lists=['applications','accounts','school-requests','payments','audit-log'];
const isList=v=>v.columns[0]?.kind==='Person'||!v.charts.length||lists.includes(v.key);
// ---- Charts. They draw the numbers the server sent and calculate none, except the share of a slice.
const colours=['var(--ds-primary)','var(--ds-brand-200)','var(--ds-accent)','var(--ds-ink)','var(--ds-border-strong)','var(--ds-brand-400)'];
const lineColours=['var(--ds-primary)','var(--ds-ink)','var(--ds-accent)','var(--ds-border-strong)'];
// Says what is under the pointer or the finger. Without a pointer the same numbers are in the table below the chart.
function tips(figure) {
  const tip=el('div','o6-tip');tip.hidden=true;tip.setAttribute('aria-hidden','true');
  figure.onpointermove=figure.onpointerdown=e=>{
    const text=e.target.getAttribute?.('data-tip');tip.hidden=!text;if(!text)return;
    const r=figure.getBoundingClientRect();tip.textContent=text;
    tip.style.left=Math.min(Math.max(e.clientX-r.left,80),Math.max(80,r.width-80))+'px';tip.style.top=(e.clientY-r.top)+'px';
  };
  figure.onpointerleave=()=>{tip.hidden=true;};
  figure.append(tip);return figure;
}
const shown=(v,unit)=>v==null?'—':unit==='%'?v+'%':String(v);
const legend=items=>el('div','o6-legend',...items.map(([colour,...words])=>{const i=el('i');i.style.background=colour;return el('span','',i,...words);}));
const known=c=>c.series.some(s=>s.values.some(v=>v!=null));
// size: 'small' in the assistant, 'wide' for a chart that has the whole row.
export function chart(c,t,size='') {
  if (t.analytics) c = t.analytics.chronological(c);
  let drawing;
  if (!known(c)) drawing = el('p','o6-notice',t.NoData);
  else if (t.analytics) drawing = t.analytics.draw(c,t);
  else drawing = c.type==='donut'?donut(c,t):columns(c,size,t);
  // The exact numbers of the drawing, for a reader who does not use a pointer or does not see it.
  const head=c.type==='donut'?c.yLabel:[c.yLabel,c.unit].filter(Boolean).join(' · ')+(c.xLabel?' / '+c.xLabel:'');
  const exact=known(c)?keep(info(t.Values+': '+c.title,el('small','',head),table([c.xLabel,...c.series.map(s=>s.name)],c.categories.map((k,i)=>[k,...c.series.map(s=>shown(s.values[i],c.unit))]))),'chart:'+c.id):null;
  const card=box(el('div','o6-title',title(c.title),exact),drawing);
  card.className+=c.type==='donut'?' o6-chart round':' o6-chart';return card;
}
// The numbers and the charts of a page. What has no data gets one line instead of an empty card, and never a zero.
export function figures(facts,charts,t,compact=false) {
  const drawn=charts.filter(known), row=[];
  for(let i=0;i<drawn.length;i++) {
    // Two charts share a row when both are small enough to be read beside each other.
    const [one,two]=[drawn[i],drawn[i+1]], narrow=c=>c.type==='donut'||c.categories.length<=7;
    const pair=two&&(!!t.analytics || (narrow(one)&&narrow(two)));
    const size=compact?'small':pair?'':'wide';
    const cards=pair?[chart(one,t,size),chart(two,t,size)]:[chart(one,t,size)];
    if(pair) i++;
    const mixed=pair&&(one.type==='donut')!==(two.type==='donut');
    cards.forEach((card,j)=>{card.className+=!pair?' whole':!mixed?' half':(j?two:one).type==='donut'?' less':' more';});
    row.push(...cards);
  }
  const present=facts.filter(f=>f.value!=null), without=[...facts.filter(f=>f.value==null).map(f=>f.label+': '+(f.note||t.NotEnough)),...charts.filter(c=>!known(c)).map(c=>c.title+': '+t.NotEnough)];
  return [present.length?el('div','o6-metrics',...present.map(f=>kpi(f,t))):null,row.length?el('div',compact?'o6-charts compact':'o6-charts',...row):null,
    without.length?el('div','o6-strip',glyph('M12 11v5m0-8h.01M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0Z'),el('div','',...without.map(s=>el('span','',s)))):null];
}
// A chart says something when it compares at least two values that are not all zero.
export const worthDrawing=c=>{const all=c.categories.map((_,i)=>c.series.map(s=>s.values[i]).filter(v=>v!=null));
  return all.filter(v=>c.type==='donut'?v[0]>0:v.length).length>1&&all.flat().some(v=>v>0);};
// One card that shows a chart or its table, never both. rows is the content of the table; same says that it holds the numbers of the chart.
export function chartOrTable(c,rows,name,t,same=true) {
  const words=t.SmartChart?[t.SmartChart,t.SmartTable]:document.documentElement.lang==='ar'?['رسم','جدول']:['Chart','Table'];
  const card=chart(c,t,'wide'), head=card.querySelector('h2'), drawing=card.lastElementChild;
  if(same) card.querySelector('.o6-info')?.remove();
  const choose=table=>{head.textContent=table?name:c.title;card.lastElementChild.replaceWith(table?rows:drawing);one.setAttribute('aria-pressed',String(!table));two.setAttribute('aria-pressed',String(table));};
  const one=el('button','',words[0]), two=el('button','',words[1]), pick=el('div','o-seg o6-pick',one,two);
  one.type=two.type='button';one.onclick=()=>choose(false);two.onclick=()=>choose(true);
  pick.setAttribute('role','group');pick.setAttribute('aria-label',c.title);
  card.firstElementChild.append(pick);choose(false);return card;
}
export function donut(c,t) {
  const values=c.series[0].values.map(v=>v??0), total=values.reduce((a,b)=>a+b,0);
  if(!total) return el('p','o6-notice',t.Empty);
  const share=v=>Math.round(v/total*1000)/10+'%', r=62, round=2*Math.PI*r;
  const art=svg('svg',{viewBox:'0 0 180 180','aria-hidden':'true',direction:'ltr'});let at=0;
  values.forEach((v,i)=>{
    if(!v)return;
    const part=v/total, middle=2*Math.PI*(at+part/2)-Math.PI/2;
    art.append(svg('circle',{cx:90,cy:90,r,fill:'none',stroke:colours[i%6],'stroke-width':36,'stroke-dasharray':part*round+' '+(1-part)*round,'stroke-dashoffset':-at*round,transform:'rotate(-90 90 90)','data-tip':c.categories[i]+': '+v+' ('+share(v)+')'}));
    if(!t.analytics && part>=.1){const label=svg('text',{x:90+r*Math.cos(middle),y:94+r*Math.sin(middle),'text-anchor':'middle',class:[0,3].includes(i%6)?'on-dark':'on-light'});label.textContent=share(v);art.append(label);}
    at+=part;
  });
  const sum=svg('text',{x:90,y:92,'text-anchor':'middle',class:'sum'}),unit=svg('text',{x:90,y:109,'text-anchor':'middle'});sum.textContent=total;unit.textContent=c.unit||t.Total;art.append(sum,unit);
  return tips(el('div','o6-donut',art,legend(c.categories.map((k,i)=>[colours[i%6],el('span','',k,el('b','',values[i]+' ('+share(values[i])+')'))]))));
}
// Bars, stacked bars and lines on one scale. The axis always starts at zero and a percentage always ends at 100.
function columns(c,size,t) {
  const small=size==='small', base=small?320:size==='wide'?1080:640;
  const n=c.categories.length, stacked=c.type==='stacked', line=c.type==='line', marks=line?lineColours:colours;
  const w=Math.max(base,n*(small?56:76)), h=small?190:size==='wide'?230:250, left=44, top=22, floor=h-30, col=(w-left)/n;
  const peak=Math.max(1,...c.categories.map((_,i)=>stacked?c.series.reduce((s,r)=>s+(r.values[i]??0),0):Math.max(0,...c.series.map(r=>r.values[i]??0))));
  const raw=peak/4, power=10**Math.floor(Math.log10(raw)), step=c.unit==='%'&&peak<=100?25:Math.max(1,[1,2,5,10].find(m=>m*power>=raw)*power), max=c.unit==='%'&&peak<=100?100:Math.ceil(peak/step)*step;
  const art=svg('svg',{viewBox:'0 0 '+w+' '+h,'aria-hidden':'true',direction:'ltr'});
  art.style.minWidth=(n*(small?44:56)+left)+'px';
  const rtl=document.documentElement.dir==='rtl', x=i=>left+(rtl?n-i-.5:i+.5)*col, y=v=>floor-v/max*(floor-top);
  const text=(words,attrs)=>{const node=svg('text',attrs);node.textContent=words;art.append(node);};
  for(let v=0;v<=max;v+=step) { art.append(svg('line',{x1:left,x2:w,y1:y(v),y2:y(v),stroke:'var(--ds-border)'})); text(shown(v,c.unit),{x:left-8,y:y(v)+4,'text-anchor':'end'}); }
  const heights=Array(n).fill(0), fit=Math.max(6,Math.floor(col/7.5));
  c.series.forEach((s,j)=>{
    const colour=marks[j%marks.length];let last=null;
    s.values.forEach((v,i)=>{
      const tip=c.categories[i]+' · '+s.name+': '+shown(v,c.unit), wide=Math.min(col*.62,110)/(stacked||line?1:c.series.length), start=x(i)-(stacked||line?wide/2:wide*c.series.length/2-j*wide);
      // Nothing recorded is said in words, or a dash where there is no room, never a bar of zero.
      if(v==null){last=null;if(!stacked&&!line)text(wide>=60?t.NoDataShort:'—',{x:start+wide/2,y:floor-6,'text-anchor':'middle'});return;}
      if(line){
        if(last) art.append(svg('line',{x1:last[0],y1:last[1],x2:x(i),y2:y(v),stroke:colour,'stroke-width':2.5}));
        art.append(svg('circle',{cx:x(i),cy:y(v),r:4.5,fill:colour,'data-tip':tip}));last=[x(i),y(v)];return;
      }
      const size=floor-y(v);
      art.append(svg('rect',{x:start,y:floor-heights[i]-size,width:Math.max(1,wide-(stacked||c.series.length===1?0:2)),height:Math.max(v===0?1:0,size),fill:colour,'data-tip':tip}));
      if(!stacked&&wide>=30) text(shown(v,c.unit),{x:start+wide/2,y:y(v)-6,'text-anchor':'middle',class:'value'});
      if(stacked) heights[i]+=size;
    });
  });
  c.categories.forEach((k,i)=>text(k.length>fit?k.slice(0,fit-1)+'…':k,{x:x(i),y:h-10,'text-anchor':'middle','data-tip':k}));
  const plot=el('div','o6-scroll o6-plot',art);plot.tabIndex=0;
  return tips(el('div','o6-figure',plot,c.series.length>1?legend(c.series.map((s,j)=>[marks[j%marks.length],s.name])):null));
}
export function hero(scope,name,description) {
  return el('header','o6-hero',scope?el('small','',scope):null,el('h1','',name),el('p','',description));
}
const moment=at=>new Intl.DateTimeFormat(document.documentElement.lang+'-u-ca-gregory-nu-latn',{dateStyle:'medium',timeStyle:'short'}).format(new Date(at));
// The numbers a reader looks for first. The others follow in the details, so a page starts with a few and loses none.
const important=['expected','submitted','rate','activeRate'], most=4;
function summary(facts) {
  if(facts.length<=6) return [facts,[]];
  const first=[...facts].sort((a,b)=>(important.indexOf(a.key)+1||9)-(important.indexOf(b.key)+1||9));
  return [first.slice(0,most),first.slice(most)];
}
let moreOpen=false;   // stays as the reader left it when the page is drawn again
// The heading, the files and the choices of the reports page. v is null while the first report is on its way or was refused.
function head(v,t,act,{list,current}) {
  const files=v?.availability==='Available'?[focusKey(fileButton('PDF',()=>act('export','pdf')),'export:PDF'),focusKey(fileButton('Excel',()=>act('export','xlsx')),'export:XLSX')]:[];
  const type=focusKey(el('select'),'type');
  for(const r of list) type.add(new Option(r.title,r.key));
  type.value=current;type.onchange=()=>act('report',type.value);
  // The place first: school, year, grade and section, and what a report cannot do without. The rest is one click away.
  const all=(v?.filters??[]).filter(f=>f.type!=='Search'), few=all.length<=4;
  const main=all.filter(f=>few||f.required||['School','Year','Grade','Section'].includes(f.type)), rest=all.filter(f=>!main.includes(f));
  const change=(key,val)=>act('filter',{key,value:val});
  const choices=filters(main,t,change), go=focusKey(button(t.ShowReport,()=>act('show'),true),'show');
  choices.prepend(field(t.ReportType,type));
  let more=null;
  if(rest.length) {
    // The second row opens with a button in the first one. A chosen filter there is never hidden.
    const used=rest.filter(f=>f.value).length, open=focusKey(button('',()=>show(more.hidden)),'more');
    more=el('div','o6-more',filters(rest,t,change));more.dataset.more='';
    const show=on=>{moreOpen=on;more.hidden=!on;open.setAttribute('aria-expanded',String(on));};
    open.append(glyph('M3 5h18l-7 8v6l-4-2v-4Z'),t.MoreFilters+(used?' · '+used:''));open.className+=' o6-morebutton';
    show(moreOpen||used>0);choices.append(open);
  }
  if (t.analytics) {
    const actions = el('div','o6-actions ar-actions',go);
    if (files.length) actions.append(el('div','o6-actions ar-files',...files));
    choices.append(actions);
    return [el('section','o-card o6-card o6-choose',choices,more)];
  }
  choices.append(go);
  return [el('header','o6-head',el('div','',el('h1','',t.Library),v?el('small','',v.scope):null),el('div','o6-actions',...files)),el('section','o6-card o6-choose',choices,more)];
}
// options.full: only inside another page, the address of the same report on the reports page, where the files are made.
// options.list and options.current: the reports of this role and the open one, for the reports page itself.
export function report(v,t,act,options) {
  const inside=!!options.full, view=el('section','o6 o6-report'), change=(k,val)=>act('filter',{key:k,value:val});
  if(!inside) view.append(...head(v,t,act,options));
  if(!v) return view;
  const name=title(v.title);name.tabIndex=-1;name.dataset.title='';
  const recorded=v.availability!=='NotRecorded', searching=v.filters.some(f=>f.type==='Search'&&f.value), missing=v.facts.filter(f=>f.value==null), [first,others]=summary(v.facts.filter(f=>f.value!=null));
  // What the report counts and how: one click away. Without data the notes say why, so they are on the page itself.
  const notes=[...v.notes,...v.facts.filter(f=>f.note&&f.value!=null).map(f=>f.label+': '+f.note)];
  const about=el('header','o6-title',name,keep(info(t.AboutFigures,el('p','',v.description),...(recorded?notes:[]).map(s=>el('p','',s)),el('small','',moment(v.generatedAt))),'notes'));
  if (t.analytics && v.scope) about.append(el('small','ar-scope',v.scope));
  if(inside) view.append(el('div','o6-head',about,link(t.FullReport,options.full)),filters(v.filters.filter(f=>f.type!=='Search'),t,change));
  else view.append(about);
  if(v.availability!=='Available') {
    const required=v.filters.find(f=>f.required&&!f.value);
    view.append(box(title(required?t.ChooseStudent:t[v.availability]),v.availability==='NotRecorded'&&!required?el('p','',t.NoValue):null,...(recorded||required?[]:v.notes.map(s=>el('p','',s))),v.availability==='Empty'&&!required?button(t.Clear,()=>act('clear')):null));
  }
  // Without recorded data there are no figures to show, not even a zero.
  const more=others.length?el('div','o6-metrics',...others.map(f=>kpi(f,t))):null, rows=recorded&&(v.totalRows||searching);
  view.append(...[...(recorded?figures([...first,...missing],v.charts,t):[]),
    recorded&&more&&(isList(v)||!rows)?keep(details(t.AllFigures,more),'figures'):null,
    rows?detailedTable(v,t,act,more&&!isList(v)?[more]:[]):null].filter(Boolean));
  return view;
}
