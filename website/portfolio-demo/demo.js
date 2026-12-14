const el = id => document.getElementById(id);
const notes = new Set();
let selected = 0;
function render() {
  const old = +el('old').value, next = +el('next').value;
  const forward = old === 1;
  const rows = old === next ? [] : (forward ? sample.changes : sample.reverse)
    .map((change,index)=>({change,index})).filter(row=>row.change.Kind!=='Unchanged');
  selected = Math.max(0, Math.min(selected,rows.length-1));
  const before = forward ? sample.before : sample.after, after = forward ? sample.after : sample.before;
  const unitTitle = c => after[c.After]?.Title || before[c.Before]?.Title || 'Untitled slide';
  el('units').replaceChildren(); el('impact').replaceChildren();
  rows.forEach(({change}, i)=>{
    const button = document.createElement('button');
    button.textContent = unitTitle(change)+'\n'+change.Label;
    button.setAttribute('aria-current',i===selected);
    button.onclick=()=>{selected=i;render();};el('units').append(button);
  });
  el('prev').disabled=selected===0;el('forward').disabled=selected>=rows.length-1;
  const row=rows[selected];
  el('kind').textContent=row?row.change.Label:'Same edition';
  el('title').textContent=row?unitTitle(row.change):'No changes';
  el('before').textContent=row?(before[row.change.Before]?.Body||'Section absent.'):'Choose two different editions.';
  el('after').textContent=row?(after[row.change.After]?.Body||'Section absent.'):'';
  const affected = row && forward ? sample.linked.filter(x=>x.Index===row.index) : [];
  if(!affected.length)el('impact').textContent='No linked reviews for this comparison.';
  for(const item of affected){
    const wrapper=document.createElement('div');wrapper.className='item';
    const title=document.createElement('strong');title.textContent=item.Kind+' · '+item.Title;
    const body=document.createElement('p');body.textContent=item.Body;
    const button=document.createElement('button');const key=row.index+'/'+item.Title;
    button.textContent=notes.has(key)?'Confirmed still correct':'Confirm still correct';
    button.disabled=notes.has(key);button.onclick=()=>{notes.add(key);render();};
    wrapper.append(title,body,button);el('impact').append(wrapper);
  }
}
for(const id of ['old','next'])el(id).onchange=()=>{selected=0;render();};
el('prev').onclick=()=>{selected--;render();};el('forward').onclick=()=>{selected++;render();};
render();
