const $=(id:string)=>document.getElementById(id)!;
const content=$('content'), guild=$('guild') as HTMLSelectElement;
const tabs=Array.from(document.querySelectorAll<HTMLButtonElement>('[data-tab]'));
const esc=(x:unknown)=>String(x??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;').replaceAll("'","&#39;");
const date=(s:string)=>s?new Date(s).toLocaleDateString('es-SV'):'—';
const selected=(a:any,b:any)=>a===b?' selected':'';
const disabled=(x:boolean)=>x?' disabled':'';
const notice=(s:string)=>'<div class="notice">'+esc(s)+'</div>';
const tag=(s:any)=>'<span class="tag">'+esc(s)+'</span>';
const empty='<p>Sin registros todavía.</p>';
let data:any, tab=0, timer:number, busy=false;
function toast(s:string){
  $('toast').textContent=s;$('toast').hidden=false;clearTimeout(timer);
  timer=window.setTimeout(()=>$('toast').hidden=true,4500);
}
function login(s:string){
  $('app').hidden=true;$('login').hidden=false;$('info').textContent=s;
  data=null;content.replaceChildren();guild.replaceChildren();
}
async function api(path:string,body={},key=''){
  const res=await fetch('/api/'+path+'?guild='+encodeURIComponent(guild.value),{
    method:'POST',headers:{'Content-Type':'application/json','X-Panel-Key':key},body:JSON.stringify(body),cache:'no-store'});
  if(!res.ok){
    if(res.status===401 || res.status===403 && path==='admin')login('Iniciá sesión con Discord o usá /panel para obtener otro enlace.');
    throw Error(res.status===403?'Acción denegada. Revisá los permisos y la jerarquía de roles.':'No se pudo completar la solicitud. Volvé a intentar.');
  }
  return res.json();
}
async function start(){
  const hash=new URLSearchParams(location.hash.slice(1)), q=new URLSearchParams(location.search);
  history.replaceState(null,'','/dashboard/');
  try{
    if(hash.has('login'))await api('login',{},hash.get('login')!);
    else if(q.has('code'))await api('callback',{code:q.get('code'),state:q.get('state')});
    else if(q.has('error'))throw Error();
    const servers=await api('guilds');
    if(!servers.length)return login('No encontramos servidores de Synapz donde tengas el permiso Administrar servidor.');
    for(const g of servers)guild.add(new Option(g.name,g.id,false,g.id===hash.get('guild')));
    await refresh();
  }catch(error){console.error(error);login(q.size||hash.size?'No se pudo validar el acceso. Usá /panel en Discord para generar un enlace nuevo.':'También podés entrar con el enlace privado de /panel en Discord.');}
}
$('signin').onclick=async()=>{try{location.assign((await api('oauth')).url)}catch{toast('Acceso temporalmente no disponible.')}};
$('logout').onclick=async()=>{try{await api('logout');location.replace('/')}catch{toast('No se pudo cerrar la sesión.')}};
$('menu').onclick=()=>document.querySelector('aside')!.classList.toggle('open');
document.querySelector('main')!.onclick=e=>{if(!(e.target as Element).closest('#menu'))document.querySelector('aside')!.classList.remove('open')};
async function refresh(){
  const id=guild.value;
  const snapshot=await api('admin');
  if(id!==guild.value)return;
  data=snapshot;$('app').hidden=false;$('login').hidden=true;
  $('server').textContent=data.name;$('user').textContent=data.me;
  render();
}
guild.onchange=()=>{tab=0;content.replaceChildren();refresh().catch(e=>toast(e.message))};
$('refresh').onclick=()=>refresh().then(()=>toast('Datos actualizados')).catch(e=>toast(e.message));
tabs.forEach((button,index)=>button.onclick=()=>{
  tab=index;document.querySelector('aside')!.classList.remove('open');render();window.scrollTo(0,0);
});
function overview(){
  const cards=[['Miembros',data.memberCount],['Reproducciones',data.plays],['Canales visibles',data.rooms.length],['Latencia',data.latency+' ms']];
  return '<div class="cards">'+cards.map(([label,value])=>'<div class="card">'+label+'<strong>'+value+'</strong></div>').join('')+
    '</div><div class="split"><article><h2>Evolución del servidor</h2><p>Últimos 30 días registrados</p><select id="metric" aria-label="Métrica"><option value="members">Miembros</option><option value="plays">Reproducciones acumuladas</option></select><div class="bars" id="chart"></div><p id="point"></p></article>'+
    '<article><h2>Últimos ingresos</h2>'+[...data.members].sort((a,b)=>Date.parse(b.joined)-Date.parse(a.joined)).slice(0,5).map(m=>'<div class="record">'+person(m)+date(m.joined)+'</div>').join('')+'</article></div>'+
    '<article><h2>Actividad reciente</h2>'+events(data.events.slice(0,5))+'</article>';
}
function chart(){
  const days=Object.entries<any>(data.days).sort().slice(-30);
  const field=($('metric') as HTMLSelectElement).value;
  const peak=Math.max(1,...days.map(([,v])=>v[field]));
  $('chart').replaceChildren();$('point').textContent='El historial comienza hoy.';
  for(const [day,values] of days){
    const button=document.createElement('button');
    button.style.height=Math.max(5,values[field]*100/peak)+'%';
    button.title=day+' · '+values[field];button.setAttribute('aria-label',button.title);
    button.onfocus=button.onclick=()=>$('point').textContent=button.title;
    $('chart').append(button);$('point').textContent=button.title;
  }
}
function person(m:any){
  return '<div class="person"><img loading="lazy" alt="" src="'+esc(m.avatar)+'"/><div><b>'+esc(m.name)+'</b>'+(m.bot?tag('Bot'):'')+'<div class="dim">@'+esc(m.username)+'</div></div></div>';
}
const roleName=(id:string)=>data.roles.find((r:any)=>r.id===id)?.name||id;
const opt=(id:string,name:string,value='')=>'<option value="'+esc(id)+'"'+selected(value,id)+'>'+esc(name)+'</option>';
const action=(value:string,label:string,off=false)=>'<button name="action" value="'+value+'"'+disabled(off)+'>'+label+'</button>';
function members(){
  return '<article><div class="line"><input id="query" type="search" placeholder="Nombre, usuario o ID" aria-label="Buscar miembros"/><select id="filter" aria-label="Rol">'+opt('','Todos los roles')+data.roles.filter((r:any)=>!r.isEveryone).map((r:any)=>opt(r.id,r.name)).join('')+'</select></div><p id="matches"></p><div id="people"></div></article>';
}
function filter(){
  const q=($('query') as HTMLInputElement).value.trim().toLowerCase(),role=($('filter') as HTMLSelectElement).value;
  const users=data.members.filter((m:any)=>(!role||m.roles.includes(role))&&[m.name,m.username,m.id].join(' ').toLowerCase().includes(q));
  $('matches').textContent=users.length+' de '+data.memberCount+' miembros';
  const p=data.permissions;
  $('people').innerHTML=users.map((m:any)=>{
    const roles=data.roles.filter((r:any)=>r.edit);
    const edit=!m.canTarget?'<p>Protegido por jerarquía o cuenta propia.</p>':
      tab===2?'<label>Motivo<input name="reason" required maxlength="200"></label><label>Duración en minutos<input name="minutes" type="number" min="1" max="40320" value="10"></label><div class="line">'+
      action('timeout','Aislar',!p.timeout||m.admin)+action('untimeout','Quitar aislamiento',!p.timeout||m.admin)+action('kick','Expulsar',!p.kick)+action('ban','Banear',!p.ban)+'</div>':
      roles.length?'<div class="line"><select name="role" aria-label="Rol a gestionar">'+roles.map((r:any)=>opt(r.id,r.name)).join('')+'</select>'+action('assign','Asignar')+action('revoke','Retirar')+'</div>':'<p>No hay roles editables.</p>';
    return '<details class="member"><summary>'+person(m)+'<span class="dim">'+date(m.joined)+'</span>'+(Date.parse(m.timeout)>Date.now()?tag('Aislado'):'')+'</summary><div class="record"><span>ID '+m.id+' · '+m.plays+' pedidos</span></div>'+m.roles.map((id:string)=>tag(roleName(id))).join('')+
      '<form data-id="'+m.id+'" data-target="'+esc(m.name)+'">'+edit+'</form></details>';
  }).join('')||'<p>No hay coincidencias.</p>';
}
function roles(){
  return '<article><h2>Roles por jerarquía</h2><form class="line"><input name="name" required maxlength="90" placeholder="Nombre del rol"/>'+action('role-create','Crear rol',!data.permissions.roles)+'</form>'+
    data.roles.map((r:any)=>'<details><summary>'+esc(r.name)+' · '+(r.isEveryone?data.memberCount:data.members.filter((m:any)=>m.roles.includes(r.id)).length)+' miembros</summary><p>'+esc(r.permissions.join(' · ')||'Sin permisos adicionales')+'</p>'+
    (r.edit?'<form data-role="'+r.id+'" data-target="'+esc(r.name)+'" class="line"><input name="name" maxlength="90" required value="'+esc(r.name)+'"/><input name="color" type="color" aria-label="Color" value="'+r.color+'"/>'+action('role-edit','Guardar rol')+action('role-delete','Eliminar rol')+'</form>':'<p>Rol protegido o sin permiso.</p>')+'</details>').join('')+'</article>';
}
function rooms(){
  return '<article><form class="line"><input name="name" maxlength="90" placeholder="Nombre" required/><select name="kind"><option value="text">Texto</option><option value="voice">Voz</option><option value="category">Categoría</option></select>'+action('channel-create','Crear',!data.permissions.channels)+'</form>'+
  data.rooms.map((c:any)=>{
    const cat=data.rooms.find((x:any)=>x.id===c.category);
    const permission=(name:string)=>'<select name="'+name+'">'+opt('Inherit','Heredar')+opt('Allow','Permitir')+opt('Deny','Denegar')+'</select>';
    return '<details><summary>'+esc((cat?cat.name+' / ':'')+c.name)+' · '+c.kind+'</summary><form data-id="'+c.id+'" data-target="'+esc(c.name)+'"><div class="line"><input name="name" maxlength="90" required value="'+esc(c.name)+'"/>'+action('channel-rename','Renombrar',!c.edit)+action('channel-delete','Eliminar',!c.edit)+'</div>'+
      '<label>Permisos por rol<select name="role" class="overwrite">'+data.roles.filter((r:any)=>r.edit||r.isEveryone).map((r:any)=>opt(r.id,r.name)).join('')+'</select></label>'+
      '<div class="line"><label>Ver canal'+permission('view')+'</label><label>Enviar mensajes'+permission('send')+'</label>'+action('channel-access','Aplicar permisos',!c.edit||!c.access)+'</div></form></details>';
  }).join('')+'</article>';
}
const labels:Record<string,string>={kick:'Expulsión',ban:'Baneo',timeout:'Aislamiento',untimeout:'Fin del aislamiento',assign:'Rol asignado',revoke:'Rol retirado',settings:'Ajustes',pause:'Pausa',resume:'Reanudación',skip:'Salto de pista',volume:'Volumen','channel-access':'Permisos de canal','channel-rename':'Canal renombrado','channel-delete':'Canal eliminado','channel-create':'Nuevo canal','role-create':'Nuevo rol','role-edit':'Rol editado','role-delete':'Rol eliminado'};
function events(list:any[]){
  return list.map(e=>'<div class="record"><time>'+esc(new Date(e.date).toLocaleString('es-SV'))+'</time><span class="grow"><b>'+esc(labels[e.action]||e.action)+'</b> · '+esc(e.target)+'</span>'+esc(e.actor)+'</div>').join('')||empty;
}
const checkbox=(k:string,label:string,value:boolean)=>'<label><input type="checkbox" name="'+k+'"'+(value?' checked':'')+'/> '+label+'</label>';
function setting(body:string){
  return '<form id="options">'+body+'<button class="primary">Guardar cambios</button></form>';
}
function channel(name:string,id:string){
  const missing=id!=='0'&&!data.channels.some((c:any)=>c.id===id);
  return '<label>Canal de avisos<select name="'+name+'">'+opt('0','Desactivado',id)+
    (missing?opt(id,'Canal sin acceso',id):'')+data.channels.map((c:any)=>opt(c.id,'#'+c.name,id)).join('')+'</select></label>'+
    (missing?notice('El bot no tiene acceso suficiente al canal actual. Elegí otro canal o revisá los permisos en Discord.'):'');
}
function message(birthday:boolean){
  const key=birthday?'celebration':'greeting';
  return '<article><h2>Mensaje de '+(birthday?'cumpleaños':'bienvenida')+'</h2>'+
    setting(channel(birthday?'birthday':'welcome',birthday?data.birthday:data.welcome)+
    '<label>Texto del mensaje<textarea id="message" required maxlength="500" name="'+key+'">'+esc(data.options[key])+'</textarea></label>'+
    '<p>Usá {usuario} para mencionar al miembro y {servidor} para el nombre del servidor.</p><h3>Vista previa</h3><div id="preview" class="preview"></div>')+'</article>';
}
function calendar(){
  const people=data.members.filter((m:any)=>m.birthday).sort((a:any,b:any)=>a.birthday.split('-').reverse().join('').localeCompare(b.birthday.split('-').reverse().join('')));
  return '<div class="split">'+message(true)+'<article><h2>Calendario</h2><p>Felicitaciones a partir de las 9:00 de El Salvador</p>'+
    (people.map((m:any)=>'<div class="record">'+tag(m.birthday.replace('-','/'))+person(m)+'</div>').join('')||'Todavía no hay fechas. Cada miembro puede registrarse con /cumpleaños poner.')+'</article></div>';
}
function music(){
  return '<div class="split"><article><div id="player"></div>'+setting(checkbox('autoplay','Autoplay al terminar la cola',data.autoplay)+checkbox('announce','Anunciar cada canción',data.options.announce))+'</article>'+
    '<article><h2>Top music</h2>'+ (data.top.map((x:any,i:number)=>'<div class="record">'+tag(i+1)+'<div class="grow">'+esc(x.title)+'<div class="dim">'+esc(x.artist)+'</div></div><b>'+x.count+'×</b></div>').join('')||empty)+'</article></div>';
}
function player(p:any){
  if(!p.connected){$('player').innerHTML='<h2>Sin reproducción</h2><p>Iniciá una canción con /play desde un canal de voz visible.</p>';return;}
  $('player').innerHTML='<small>'+esc(p.channel)+'</small><h2>'+esc(p.title||'Sin pista')+'</h2><p>'+esc(p.artist)+'</p>'+
    (p.duration?'<progress max="'+p.duration+'" value="'+(p.position||0)+'"></progress>':'')+
    '<form><div class="line">'+(p.paused?action('resume','Reanudar'):action('pause','Pausar',!p.title))+action('skip','Siguiente',!p.title)+'</div>'+
    '<label>Volumen (%)<input name="volume" type="number" min="0" max="100" value="'+Math.min(100,p.volume)+'"/></label>'+action('volume','Aplicar volumen')+'</form>'+
    '<h3>Cola</h3>'+(p.queue.map((x:string,i:number)=>'<div class="record">'+tag(i+1)+esc(x)+'</div>').join('')||'<p>Cola vacía</p>');
}
function render(){
  tabs.forEach((b,i)=>b.setAttribute('aria-current',String(i===tab)));
  $('title').textContent=tabs[tab].textContent;
  const o=data.options,p=data.permissions;
  const missing=tab===2?[!p.timeout&&'Moderar miembros',!p.kick&&'Expulsar',!p.ban&&'Banear']:tab===3?[!p.roles&&'Gestionar roles']:tab===4?[!p.channels&&'Gestionar canales',!p.access&&'Gestionar roles']:[];
  const issues=missing.filter(Boolean);
  const views=[overview,members,members,roles,rooms,music,
    ()=>'<article><h2>Alertas de ofertas</h2><p>Revisión cada seis horas · El Salvador</p>'+setting(channel('deals',o.deals)+
      '<label>Descuento mínimo (%)<input required name="discount" type="number" value="'+o.discount+'" min="1" max="100"/></label>'+
      ['Steam','Xbox','Epic Games'].map(s=>checkbox(s,s,o.stores.split(',').includes(s))).join(''))+'</article>',
    calendar,()=>message(false),
    ()=>'<article><h2>Alertas de directos</h2><p>Twitch y TikTok comparten el canal de avisos. Separa los usuarios con comas.</p>'+setting(channel('twitch',o.twitch)+'<label>Twitch · hasta 20 usuarios<textarea name="streamers">'+esc(o.streamers)+'</textarea></label><label>TikTok · hasta 20 usuarios<textarea name="tikTok" placeholder="@usuario, @otro">'+esc(o.tikTok??'')+'</textarea></label>')+'</article>',
    ()=>'<article><h2>Actividad de Synapz</h2><p>Últimos 250 ingresos y acciones del panel</p>'+events(data.events)+'</article>',
    ()=>'<article><h2>Comportamiento del bot</h2>'+setting(checkbox('autoplay','Autoplay',data.autoplay)+checkbox('announce','Anunciar cada canción',o.announce))+
      '<h3>Permisos disponibles para vos y Synapz</h3>'+Object.entries({Moderación:p.timeout,Expulsión:p.kick,Baneo:p.ban,Roles:p.roles,Canales:p.channels}).map(([k,v])=>'<div class="record"><span class="grow">'+k+'</span>'+tag(v?'Disponible':'Falta permiso')+'</div>').join('')+'</article>'];
  content.innerHTML=(issues.length?notice('Faltan permisos del usuario o del bot: '+issues.join(', ')):'')+views[tab]();
  if(tab===0){chart();$('metric').onchange=chart;}
  if(tab===1||tab===2){filter();$('query').oninput=filter;$('filter').onchange=filter;}
  if(tab===2)content.insertAdjacentHTML('beforeend','<article><h2>Sanciones del panel</h2>'+events(data.events.filter((e:any)=>['timeout','untimeout','kick','ban'].includes(e.action)))+'</article>');
  if(tab===4)document.querySelectorAll<HTMLSelectElement>('.overwrite').forEach(sel=>{
    const update=()=>{
      const form=sel.form!;
      const overwrite=data.rooms.find((x:any)=>x.id===form.dataset.id).overrides.find((x:any)=>x.id===sel.value);
      for(const key of ['send','view'])(form.elements.namedItem(key) as HTMLSelectElement).value=overwrite?.[key]||'Inherit';
    };
    sel.onchange=update;update();
  });
  if(tab===5)player(data.player);
  if(tab===7||tab===8){
    const field=$('message') as HTMLTextAreaElement;
    const preview=()=>$('preview').textContent=field.value.replaceAll('{usuario}','@'+data.me).replaceAll('{servidor}',data.name);
    field.oninput=preview;preview();
  }
}
function confirmAction(message:string){
  const modal=document.querySelector('dialog')!;
  modal.querySelector('p')!.textContent=message;
  return new Promise<boolean>(resolve=>{
    $('confirm').onsubmit=e=>{e.preventDefault();modal.close('yes')};
    $('cancel').onclick=()=>modal.close('no');
    modal.onclose=()=>resolve(modal.returnValue==='yes');
    modal.returnValue='';modal.showModal();
  });
}
content.addEventListener('submit',async e=>{
  e.preventDefault();
  const form=e.target as HTMLFormElement, button=(e as SubmitEvent).submitter as HTMLButtonElement;
  if(busy||!button||button.disabled||data.id!==guild.value)return;
  const fields=Object.fromEntries(new FormData(form));
  const action=button.value||'settings';
  let payload:any={...fields,...form.dataset,action};
  if(action==='settings'){
    payload={...data.options,welcome:data.welcome,birthday:data.birthday,autoplay:data.autoplay,...fields,action};
    for(const k of ['autoplay','announce'])if(form.elements.namedItem(k))payload[k]=fields[k]==='on';
    if(tab===6){
      payload.stores=['Steam','Xbox','Epic Games'].filter(k=>fields[k]).join(',');
      if(!payload.stores)return toast('Elegí al menos una tienda.');
    }
    payload.discount=String(payload.discount);
  }else if(!['pause','resume','volume'].includes(action)){
    const subject=payload.target||payload.name||data.player.title;
    const role=payload.role?' · '+roleName(payload.role):'';
    if(!await confirmAction(button.textContent+' · '+subject+role+' en '+data.name+'?'))return;
    payload.confirmed=true;
  }
  busy=true;button.disabled=true;
  try{await api('action',payload);await refresh();toast('Cambios aplicados.');}
  catch(error){toast((error as Error).message);}
  finally{busy=false;button.disabled=false;}
});
setInterval(async()=>{
  if(!data||document.hidden||busy||document.querySelector('dialog[open]'))return;
  try{
    if(tab===5&&!$('player')?.contains(document.activeElement)){
      const id=guild.value;const result=await api('player');
      if(tab===5&&data&&guild.value===id&&!$('player')?.contains(document.activeElement)){data.player=result;player(result);}
    }
  }catch{}
},10000);
setInterval(async()=>{
  if(!data||busy)return;
  try{
    const servers=await api('guilds');
    if(!servers.some((s:any)=>s.id===guild.value))return login('El acceso a este servidor ya no está disponible.');
    if(tab===0&&!document.hidden)await refresh();
  }catch{if(data)toast('No se pudo actualizar.');}
},60000);
start();
