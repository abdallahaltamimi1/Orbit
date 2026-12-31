// Enhance only the authorized school pages. Keep the original forms and action links.
(() => {
 const tabs=document.querySelector('[data-meeting-tabs]');
 if(!tabs)return;
 const learning=tabs.dataset.meetingTabs==='learning', root=tabs.parentElement;
 const ar=document.documentElement.lang.startsWith('ar'), t=(en,arabic)=>ar?arabic:en;
 const date=(d,options)=>new Intl.DateTimeFormat(ar?'ar-JO':'en-GB',{timeZone:'Asia/Amman',...options}).format(d);
 const make=(tag,cls,text)=>{const e=document.createElement(tag);e.className=cls;if(text)e.textContent=text;return e};
 const head=root.querySelector('.o-pagehead');
 if(!head||!root.querySelector(learning?'.mt-list':'.o-toolbar'))return;
 root.classList.add('hub');
 head.classList.add('hub-head');head.querySelector('.o-btn')?.classList.add('hub-primary');
 head.querySelector('h1').textContent=t('ORBIT Meeting Hub','مركز اجتماعات ORBIT');
 const art=make('span','hub-art');
 art.setAttribute('aria-hidden','true');
 art.innerHTML='<svg viewBox="0 0 180 108" fill="none" stroke="currentColor" stroke-width="3"><g transform="rotate(-10 90 54)"><rect x="56" y="22" width="68" height="64" rx="13"/><path d="M56 42h68M74 14v16m32-16v16M76 61l10 10 19-19" stroke-linecap="round"/></g><g class="hub-orbit"><ellipse cx="90" cy="54" rx="86" ry="27" transform="rotate(-19 90 54)" stroke-width="1"/><circle cx="159" cy="21" r="5" fill="currentColor"/></g></svg>';
 head.prepend(art);
 const stats=make('div','hub-stats');head.after(stats);
 const metrics=[t('Upcoming meetings','اجتماعات قادمة'),t('Scheduled interviews','مقابلات مجدولة'),t('Completed','مكتملة'),t('Cancelled','ملغاة')].map(label=>{
 const box=make('div','hub-stat'),n=make('strong','','…');box.append(n,make('span','',label));stats.append(box);return n});
 const tools=make('div','hub-tools'),search=make('input','o-input');
 search.classList.add('hub-query');search.type='search';search.placeholder=t('Search this view…','بحث في هذا العرض…');search.setAttribute('aria-label',search.placeholder);
 tools.append(search);
 const old=root.querySelector(learning?'.mt-list':'.o-tablewrap');
 if(learning)tools.append(old.querySelector('.mt-filter'));
 else {
 const form=root.querySelector('form.o-toolbar');form.querySelector('select').classList.add('hub-select');form.className='hub-filter';tools.append(form);
 const action=head.querySelector('a');if(action){action.textContent=t('Teaching opportunities','فرص التدريس');action.classList.remove('secondary')}
 }
 const modes=make('div','hub-modes'),board=make('section','hub-board');
 tools.append(modes);tabs.after(tools,board);
 const cards=[], now=Date.now();
 for(const row of old?.querySelectorAll('[data-start]')||[]){
 const start=new Date(row.dataset.start),state=row.dataset.state;
 const card=make('article','hub-card'),title=learning?row.querySelector('h3').textContent:row.cells[1].textContent;
 const info=make('div','hub-info'),foot=make('div','hub-actions');
 const badge=learning?row.querySelector('.o-badge'):row.cells[3].firstElementChild;
 const avatar=make('span','hub-avatar',learning?date(start,{day:'2-digit'}):title.trim().slice(0,1));
 avatar.setAttribute('aria-hidden','true');
 const name=make('h3','',title);name.dir='auto';info.append(name);
 if(learning){
 const audience=row.querySelector('p:last-of-type');
 info.append(audience);
 const duration=row.querySelector('p')?.textContent.split('·').pop();
 if(duration)info.append(make('p','o-sub',duration.trim()));
 }
 else info.append(make('p','o-sub',row.cells[0].textContent));
 const when=make('time','hub-when',date(start,{weekday:'short',day:'numeric',month:'short',year:'numeric',hour:'2-digit',minute:'2-digit',hourCycle:'h23'}));when.dateTime=start.toISOString();
 if(badge){badge.classList.add('hub-status');foot.append(badge)}
 foot.append(...row.querySelectorAll('a.o-btn'));
 card.append(avatar,info,when,foot);
 if(state==='Live'&&Date.parse(row.dataset.end)>now){card.classList.add('hub-live');setTimeout(()=>card.classList.remove('hub-live'),Date.parse(row.dataset.end)-now)}
 cards.push({card,start,state,day:date(start,{year:'numeric',month:'long',day:'numeric'})});
 }
 if(cards.length)old.hidden=true;
 cards.sort((a,b)=>a.start-b.start);
 if(learning&&location.search.includes('view=past'))cards.reverse();
 const next=cards.find(x=>x.start>now&&['Upcoming','Scheduled'].includes(x.state));
 if(next){
 next.card.classList.add('hub-next');
 const clock=make('strong','hub-clock');next.card.append(clock);
 const tick=()=>{const seconds=Math.ceil((next.start-Date.now())/1000);
 if(seconds<=0){clock.remove();clearInterval(timer);return}
 clock.textContent=t('Up next · ','التالي · ')+Math.floor(seconds/86400)+t('d ','ي ')+[Math.floor(seconds/3600)%24,Math.floor(seconds/60)%60,seconds%60].map(n=>String(n).padStart(2,'0')).join(':')};
 const timer=setInterval(tick,1000);tick();
 }
 let mode='cards';
 function draw(){
 board.replaceChildren();board.dataset.mode=mode;
 const rows=cards.filter(x=>x.card.textContent.toLowerCase().includes(search.value.trim().toLowerCase()));
 for(const button of modes.children)button.setAttribute('aria-pressed',button.dataset.mode===mode);
 if(!rows.length&&cards.length)board.append(make('p','o-sub',t('No matches','لا توجد نتائج')));
 let last='';
 for(const [i,x] of rows.entries()){
 if(x.day!==last){
 const heading=make('h2','hub-day',x.day);board.append(heading);last=x.day;
 }
 x.card.style.animationDelay=Math.min(i,6)*35+'ms';board.append(x.card);
 }
 if(mode==='calendar'&&rows.length){
 const months=new Map();
 for(const x of rows){
 const key=date(x.start,{month:'long',year:'numeric'});
 if(!months.has(key))months.set(key,[]);
 months.get(key).push(x);
 }
 for(const [key,items] of [...months].reverse()){
 const cal=make('section','hub-month'),grid=make('div','hub-grid');
 cal.append(make('h2','',key),grid);board.prepend(cal);
 for(let k=0;k<7;k++)grid.append(make('span','',date(new Date(Date.UTC(2024,0,7+k)),{weekday:'short'})));
 const local=new Date(items[0].start.toLocaleString('en-US',{timeZone:'Asia/Amman'}));
 const first=new Date(local.getFullYear(),local.getMonth(),1),days=new Date(local.getFullYear(),local.getMonth()+1,0).getDate();
 for(let d=1;d<=days;d++){
 const hits=items.filter(x=>date(x.start,{day:'numeric'})===date(new Date(Date.UTC(2024,0,d)),{day:'numeric'}));
 const cell=make(hits.length?'button':'span','',String(d));if(d===1)cell.style.gridColumnStart=first.getDay()+1;
 if(hits.length){cell.title=hits.map(x=>x.card.querySelector('h3').textContent).join(' · ');cell.setAttribute('aria-label',hits[0].day+' '+cell.title);cell.onclick=()=>{hits[0].card.tabIndex=-1;hits[0].card.focus();hits[0].card.scrollIntoView({block:'center'})}}
 grid.append(cell);
 }
 }
 }
 }
 for(const [key,label] of [['cards',t('Cards','بطاقات')],['list',t('List','قائمة')],['calendar',t('Calendar','تقويم')]]){
 const b=make('button','',label);b.dataset.mode=key;b.onclick=()=>{mode=key;draw()};modes.append(b);
 }
 search.oninput=draw;draw();
 // Count only rows returned by the same permission-filtered MVC routes.
 async function load(url){
 const r=await fetch(url);if(!r.ok||r.redirected)throw Error();
 const doc=new DOMParser().parseFromString(await r.text(),'text/html');
 if(!doc.querySelector('[data-meeting-tabs]'))throw Error();
 return doc;
 }
 async function counts(){
 const links=tabs.querySelectorAll('a'),school=new URL(links[1].href);
 const interviews=await load(links[0].href);
 const states=doc=>Array.from(doc.querySelectorAll('[data-start]'),r=>r.dataset.state);
 const jobs=states(interviews);
 let page=interviews;
 const seen=new Set();
 while(true){
 const href=page.querySelector('.o-pages a:last-child:not([aria-disabled])')?.getAttribute('href');
 if(!href||seen.has(href))break;
 const url=new URL(href,location.origin);
 if(url.origin!==location.origin||url.pathname!=='/meetings')break;
 seen.add(href);
 page=await load(url);
 jobs.push(...states(page));
 }
 metrics[1].textContent=jobs.filter(s=>s==='Scheduled').length;
 const future=states(await load(school));metrics[0].textContent=future.filter(s=>s==='Upcoming').length+(future.length===100?'+':'');
 school.searchParams.set('view','past');
 const past=states(await load(school));
 for(const [i,status] of [[2,'Completed'],[3,'Cancelled']])metrics[i].textContent=jobs.filter(s=>s===status).length+past.filter(s=>s===(i===2?'Past':status)).length+(past.length===100?'+':'');
 }
 counts().catch(()=>metrics.forEach(n=>{if(n.textContent==='…')n.textContent='—'}));
})();
