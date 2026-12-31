import {el,box,title,hero,details,field,button,link,keep,focusKey} from './report.js';
const para=(text,cls='')=>text?el('p',cls,text):null;
function input(tag,name,val,max){
  const n=el(tag); n.name=name;n.value=val??'';if(max)n.maxLength=max;return n;
}
export function notice(message,action,handler){
  const n=el('aside','o6-notice',message,action?button(action,handler):null);n.setAttribute('role','status');return n;
}
// Catalog controls come from the existing form, with its original names and selected values.
export function lessonCreator(m,t,act){
  const form=el('form','o6'), resources=input('textarea','AvailableResources',m.availableResources,200);
  const mode=el('select');mode.name='StrategyMode';
  for(const [key,label] of [['recommend',t.Recommend],['manual',t.Manual]])mode.add(new Option(label,key));
  mode.value=m.strategyMode??'recommend';
  function check(name,val,label,selected){
    const c=input('input',name,val);c.type='checkbox';c.checked=selected;return el('label','o6-choice',c,label);
  }
  const choices=el('fieldset','o6-choices',el('legend','',t.Strategies),...m.strategies.map(s=>check('Strategies',s.code,s.name,m.selected?.includes(s.code))),field(t.Custom,input('input','CustomStrategy',m.customStrategy,100)));
  const sync=()=>{choices.disabled=choices.hidden=mode.value!=='manual';const selected=choices.querySelectorAll(':checked').length;for(const c of choices.querySelectorAll('[type=checkbox]'))c.disabled=!c.checked&&selected>=(m.maxStrategies??6);};
  choices.onchange=mode.onchange=sync;sync();
  form.append(hero(t.Teacher,t.Create,t.Brief),el('div','o6-workspace',el('div','o6-stack',box(title(t.Lesson),m.catalogControls),box(title(t.Approach),field(t.Strategies,mode),choices,field(t.Resources,resources))),el('aside','o6-stack',box(title(t.Outputs),el('p','',t.Included),check('Outputs','preparation',t.Preparation,m.outputs?.includes('preparation')),check('Outputs','pptx',t.Slides,m.outputs?.includes('pptx'))),box(title(t.Plan),m.preview??el('p','',t.PreviewHint)))));
  const go=el('button','o6-primary',t.Create);go.type='submit';form.append(go);form.onsubmit=e=>{e.preventDefault();act('create',new FormData(form));};return form;
}
export function phasePlan(p,t){
  return box(title(t.Plan),el('strong','',(p.totalMinutes==null?'':p.totalMinutes+' / ')+p.durationMinutes+' '+t.Minutes),para(p.reason),el('ol','o6-phases',...p.phases.map(ph=>el('li','',el('strong','',ph.name),el('small','',ph.minutes+' '+t.Minutes+' · '+ph.strategyName),el('p','',ph.teacher),el('p','',ph.students))))); 
}
// The optional documents of a saved lesson. A document that failed never hides the lesson or another document.
export function lessonDocuments(items,t,act){
  return box(title(t.Documents),...items.map(o=>{
    const row=el('div','o6-source',el('strong','',o.kind==='pptx'?t.Slides:t.Preparation),
      el('span','o-badge'+(o.status!=='Ready'?'':o.warning?' warning':' success'),o.status==='Failed'?t.FailedState:o.status==='Ready'&&o.warning?t.ReadyWarning:t[o.status]),
      para(o.message),o.outdated?para(t.Outdated):null);
    const warning=o.warningMessage?el('p','o6-over',o.warningMessage,' '):null;
    if(warning){
      const review=o.warning==='LessonNeedsReview', a=el('a','',review?t.ToReview:t.ToQuestions);
      a.href=location.pathname+(review?'#tl-review':'#tl-assessment');
      if(review||o.warning.startsWith('Assessment'))warning.append(a);
      row.append(warning);
    }
    const actions=el('div','o6-actions');
    if(o.openUrl)actions.append(link(t.Open,o.openUrl));
    if(o.downloadUrl)actions.append(link(t.Download,o.downloadUrl));
    if(o.canBuild)actions.append(focusKey(button(o.status==='Failed'?t.Retry:o.outdated?t.Update:o.status==='Ready'?t.MakeAgain:t.Make,()=>act('build',o)),'build:'+o.kind));
    row.append(actions);return row;
  }));
}
// The plan of a saved lesson: phases that can be edited, and another strategy. The server checks the minutes and the four stages again.
export function planEditor(p,strategies,t,act){
  const by={Teacher:t.ByTeacher,Ai:t.ByAi,Rules:t.ByRules}, root=box(title(t.Phases));
  root.append(el('p','',t.Outcome+': '+(p.outcome==='NotRecorded'?t.NotRecordedLesson:t[p.outcome]??p.outcome??'—')));
  if(p.assessmentProblem){const a=el('a','',t.ToQuestions);a.href=location.pathname+'#tl-assessment';root.append(el('p','o6-over',t[p.assessmentProblem],' ',a));}
  if(p.missingContent.length)root.append(el('p','',t.MissingContent+': '+p.missingContent.map(c=>t['Has.'+c]??c).join(' · ')));
  if(!p.hasPlan)root.append(el('p','',t.NoPlan));
  else{
    root.append(el('p','',[...p.strategies.map(s=>s.name),p.customStrategy].filter(Boolean).join(' · ')+' ('+(by[p.chosenBy]??'')+')'),...[para(p.reason)].filter(Boolean));
    const total=el('strong'), rows=p.phases.map(ph=>{
      const f={name:input('input','name',ph.name),minutes:input('input','minutes',ph.minutes),teacher:input('textarea','teacher',ph.teacher),students:input('textarea','students',ph.students)};
      f.minutes.type='number';f.minutes.min=1;
      for(const n of Object.values(f))n.disabled=!p.canEdit;
      return {ph,f,node:keep(details(ph.number+'. '+ph.name+' · '+ph.minutes+' '+t.Minutes+' · '+ph.strategyName,ph.general?el('small','',t.General):null,
        el('div','o6-phase',field(t.PhaseName,f.name),field(t.Minutes,f.minutes),field(t.TeacherRole,f.teacher),field(t.StudentRole,f.students))),'phase:'+ph.number)};
    });
    const sum=()=>{const n=rows.reduce((s,r)=>s+(+r.f.minutes.value||0),0);total.textContent=n+' / '+p.durationMinutes+' '+t.Minutes;total.className=n===p.durationMinutes?'':'o6-over';};
    for(const r of rows)r.f.minutes.oninput=sum; sum();
    const check=input('textarea','check',p.check);check.disabled=!p.canEdit;
    root.append(total,...rows.map(r=>r.node),field(t.Check,check));
    if(p.canEdit)root.append(focusKey(button(t.SavePhases,()=>act('save',{version:p.version,check:check.value,phases:rows.map(({ph,f})=>({stage:ph.stage,strategy:ph.strategy,general:ph.general&&f.teacher.value===ph.teacher&&f.students.value===ph.students,
      name:f.name.value.trim(),minutes:+f.minutes.value,teacher:f.teacher.value,students:f.students.value}))}),true),'save'));
  }
  if(p.canEdit){
    const chosen=new Set(p.strategies.map(s=>s.code)), marks=strategies.items.map(s=>{const c=input('input','Strategies',s.code);c.type='checkbox';c.checked=chosen.has(s.code);return el('label','o6-choice',c,s.name);});
    const custom=input('input','CustomStrategy',p.customStrategy,100), resources=input('input','AvailableResources',p.availableResources,200), group=el('div','o6-choices',...marks);
    const picked=()=>[...group.querySelectorAll(':checked')].map(c=>c.value);
    const limit=()=>{for(const c of group.querySelectorAll('input'))c.disabled=!c.checked&&picked().length>=strategies.max;};
    group.onchange=limit;limit();
    root.append(keep(details(t.ChangeStrategy,group,field(t.Custom,custom),field(t.Resources,resources),focusKey(button(t.Replace,()=>{
      if(picked().length||custom.value.trim())act('strategy',{version:p.version,strategies:picked(),customStrategy:custom.value,availableResources:resources.value});
    }),'replace')),'strategy'));
  }
  return root;
}
