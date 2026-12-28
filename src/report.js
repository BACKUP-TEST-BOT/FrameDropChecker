const defs=[['프레임','',2,0],['그래픽카드 사용률','%',3,100],['가장 바쁜 CPU 코어','%',4,100],['다른 프로그램 CPU 사용','%',5,0],['남은 메모리','GB',6,0],['그래픽 메모리 사용','GB',7,0],['읽기 1회 시간','ms',8,0],['그래픽카드 온도','도',9,100],['그래픽카드 전력 (한도 대비)','%',10,0],['CPU 전력','W',11,0]];
const NS='http://www.w3.org/2000/svg',W=900,H=130,L=44,R=12,T=8,B=20,box=document.getElementById('charts'),views=[];
const el=(n,a,t)=>{const x=document.createElementNS(NS,n);for(const k in a)x.setAttribute(k,a[k]);if(t!=null)x.textContent=t;return x};
const X=i=>L+(W-L-R)*(P.length<2?0:i/(P.length-1));
const nice=v=>{const p=Math.pow(10,Math.floor(Math.log10(v)));for(const m of [1,2,4,5,10])if(m*p>=v)return m*p;return v};
for(const [name,unit,c,fixed] of defs){
  const vals=P.map(p=>p[c]).filter(v=>v!=null);if(!vals.length)continue;
  const low=vals.reduce((a,b)=>Math.min(a,b)),high=vals.reduce((a,b)=>Math.max(a,b)),top=fixed||nice(Math.max(1,high)),Y=v=>T+(H-T-B)*(1-Math.min(v,top)/top);
  const fig=document.createElement('figure'),cap=document.createElement('figcaption'),b=document.createElement('b'),out=document.createElement('span');
  b.textContent=name;cap.append(b,out);
  const s=el('svg',{viewBox:`0 0 ${W} ${H}`,role:'img','aria-label':`${name} 최저 ${low}${unit}, 최고 ${high}${unit}`,tabindex:0});
  let from=-1;for(let i=0;i<=P.length;i++){const on=i<P.length&&P[i][1];if(on&&from<0)from=i;if(!on&&from>=0){s.append(el('rect',{x:X(from)-1,y:T,width:Math.max(3,X(i-1)-X(from)+2),height:H-T-B,class:'dip'}));from=-1}}
  for(const v of [0,top/2,top]){s.append(el('line',{x1:L,x2:W-R,y1:Y(v),y2:Y(v),class:'grid'}));s.append(el('text',{x:L-6,y:Y(v)+4,'text-anchor':'end'},String(v)))}
  const ticks=Math.min(5,P.length-1);for(let t=0;t<=ticks;t++){const i=ticks?Math.round(t*(P.length-1)/ticks):0;s.append(el('text',{x:X(i),y:H-4,'text-anchor':t===0?'start':t===ticks?'end':'middle'},P[i][0].slice(0,5)))}
  let d='',pen=false;P.forEach((p,i)=>{if(p[c]==null){pen=false;return}d+=(pen?'L':'M')+X(i).toFixed(1)+' '+Y(p[c]).toFixed(1);pen=true});
  s.append(el('path',{d,class:'series'}));
  const hair=el('line',{y1:T,y2:H-B,class:'hair',visibility:'hidden'});s.append(hair);fig.append(cap,s);box.append(fig);
  const idle=()=>{out.textContent=`최저 ${low}${unit}, 최고 ${high}${unit}`};idle();views.push({s,hair,out,idle,c,unit});
}
let cur=0;
const show=i=>{cur=Math.max(0,Math.min(P.length-1,i));for(const v of views){v.hair.setAttribute('x1',X(cur));v.hair.setAttribute('x2',X(cur));v.hair.setAttribute('visibility','visible');const n=P[cur][v.c];v.out.textContent=`${P[cur][0]}  ${n==null?'값 없음':n+v.unit}`}};
const hide=()=>{for(const v of views){v.hair.setAttribute('visibility','hidden');v.idle()}};
for(const v of views){
  v.s.addEventListener('pointermove',e=>{const r=v.s.getBoundingClientRect();show(Math.round(((e.clientX-r.left)/r.width*W-L)/(W-L-R)*(P.length-1)))});
  v.s.addEventListener('pointerleave',hide);v.s.addEventListener('focus',()=>show(cur));v.s.addEventListener('blur',hide);
  v.s.addEventListener('keydown',e=>{if(e.key==='ArrowRight'||e.key==='ArrowLeft'){show(cur+(e.key==='ArrowRight'?1:-1));e.preventDefault()}});
}
document.getElementById('tablebox').addEventListener('toggle',e=>{
  const t=document.getElementById('datatable');if(!e.target.open||t.rows.length)return;
  const add=(cells,tag)=>{const r=t.insertRow();for(const c of cells){const x=document.createElement(tag);x.textContent=c==null?'':c;r.append(x)}};
  add(['시각',...defs.map(d=>d[1]?`${d[0]} (${d[1]})`:d[0])],'th');for(const p of P)add([p[0],...defs.map(d=>p[d[2]])],'td');
});
