const el = (id:string)=>document.getElementById(id)!;
const text = (id:string,value:string)=>el(id).textContent=value;
const node = (tag:string,value:string)=>{
  const element=document.createElement(tag);
  element.textContent=value;
  return element;
};
interface Offer {store:string; title:string; price:number; currency:string; discount:number; url:string}
let offers:Offer[]=[];
let store='Todas';
function renderOffers(){
  const list=el('offers');
  list.replaceChildren();
  for(const game of offers.filter(x=>store==='Todas'||x.store.includes(store))){
    const link=document.createElement('a');
    link.className='row';
    link.href=game.url;
    link.target='_blank';
    link.rel='noopener noreferrer';
    const title=node('span',game.title);
    title.append(node('small',game.store));
    link.append(title,node('i','−'+game.discount+'%'),node('b',game.price===0?'Gratis':game.price.toFixed(2)+' '+game.currency));
    list.append(link);
  }
  if(!list.childElementCount) list.textContent='No hay ofertas destacadas por ahora.';
}
document.querySelectorAll<HTMLButtonElement>('[data-store]').forEach(button=>button.onclick=()=>{
  store=button.dataset.store!;
  document.querySelectorAll('[data-store]').forEach(b=>b.setAttribute('aria-pressed',String(b===button)));
  renderOffers();
});
let toastTimer:number;
document.querySelectorAll<HTMLButtonElement>('[data-copy]').forEach(button=>button.onclick=async()=>{
  const command=button.dataset.copy!;
  try { await navigator.clipboard.writeText(command); text('toast',command+' copiado'); }
  catch { window.prompt('Copiá este comando',command);return; }
  el('toast').hidden=false;
  clearTimeout(toastTimer);
  toastTimer=window.setTimeout(()=>el('toast').hidden=true,2200);
});
async function refresh(){
  try{
    const response=await fetch('/api/summary',{cache:'no-store'});
    if(!response.ok)throw Error();
    const data=await response.json();
    el('status').classList.toggle('live',data.online);
    text('status',data.online?'Bot en línea':'Bot desconectado');
    for(const id of ['members','plays','tracks'])text(id,data[id].toLocaleString('es-SV'));
    text('autoplay',data.autoplay?'Activo':'Inactivo');
    el('ranking').replaceChildren();
    el('empty').hidden=!!data.top.length;
    for(const [index,song] of data.top.entries()){
      const row=node('div','');
      row.className='row';
      const title=node('span',song.title);
      title.append(node('small',song.artist));
      row.append(node('b',String(index+1).padStart(2,'0')),title,node('b',song.count+'×'));
      el('ranking').append(row);
    }
    if(!el('offers').childElementCount || JSON.stringify(offers)!==JSON.stringify(data.offers)){
      offers=data.offers;renderOffers();
    }
    text('updated','Actualizado a las '+new Date().toLocaleTimeString('es-SV'));
  }catch{
    text('status','Sin conexión al bot');
    el('status').classList.remove('live');
    if(!offers.length)text('offers','No se pudieron consultar las tiendas.');
  }
}
if(location.hash.startsWith('#login='))location.replace('/dashboard/'+location.hash);
refresh();
setInterval(refresh,30000);
