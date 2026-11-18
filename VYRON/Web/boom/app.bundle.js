/* VYRON BOOM ARENA — bundle exclusivo STREAM v1.10.0. Gerado com npm run build. */

/* --- shop-catalog.js --- */
/* Alpha 2.3.23 — catálogo de preços compartilhado pelo servidor e navegador. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaShopCatalog=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const SKINS=Object.freeze([
  {id:'classic',label:'Clássica',cost:0,color:'#ffd992',detail:'Visual original',base:'classic'},
  {id:'mint',label:'Menta',cost:80,color:'#8af1d0',detail:'Tons refrescantes',base:'mint'},
  {id:'sunset',label:'Pôr do sol',cost:140,color:'#ffa58b',detail:'Brilho de aventura',base:'sunset'},
  {id:'galaxy',label:'Galáxia',cost:240,color:'#b59eff',detail:'Reflexos espaciais',base:'galaxy'},
  {id:'gold',label:'Dourada',cost:400,color:'#ffe174',detail:'Visual de campeão',base:'gold'},
  {id:'copper',label:'Cobre',cost:580,color:'#e89b5e',detail:'Armadura metálica',base:'sunset',filter:'sepia(.35) saturate(1.2)'},
  {id:'ocean',label:'Oceano',cost:750,color:'#54c9ff',detail:'Mar profundo',base:'mint',filter:'hue-rotate(40deg) saturate(1.3)'},
  {id:'ruby',label:'Rubi',cost:980,color:'#ff6372',detail:'Vermelho valente',base:'sunset',filter:'hue-rotate(-22deg) saturate(1.5)'},
  {id:'emerald',label:'Esmeralda',cost:1250,color:'#70e88b',detail:'Brilho da selva',base:'mint',filter:'hue-rotate(-28deg) saturate(1.2)'},
  {id:'aurora',label:'Aurora',cost:1750,color:'#8ceafa',detail:'Luzes do céu',base:'galaxy',filter:'hue-rotate(75deg) saturate(1.25)'},
  {id:'shadow',label:'Sombra',cost:2400,color:'#8e94b0',detail:'Mistério noturno',base:'galaxy',filter:'brightness(.75) saturate(.5)'},
  {id:'royal',label:'Realeza',cost:3600,color:'#f6bcf9',detail:'Traje lendário',base:'gold',filter:'hue-rotate(32deg) saturate(1.2)'},
  {id:'prism',label:'Prisma Vivo',cost:4400,color:'#8becff',detail:'Pelagem prismática luminosa',base:'galaxy',filter:'hue-rotate(105deg) saturate(1.65)'},
  {id:'ember',label:'Brasa Mística',cost:5900,color:'#ff986b',detail:'Brilho de brasas nos contornos',base:'sunset',filter:'sepia(.18) saturate(1.85) contrast(1.08)'},
  {id:'glacier',label:'Cristal Glacial',cost:7300,color:'#a4dfff',detail:'Cores do gelo encantado',base:'mint',filter:'hue-rotate(64deg) saturate(1.4) brightness(1.08)'},
  {id:'obsidian',label:'Obsidiana Real',cost:9200,color:'#b0a6d1',detail:'Armadura escura iridescente',base:'galaxy',filter:'brightness(.68) saturate(1.25) contrast(1.2)'},
  {id:'chaos-storm',label:'Relâmpago Caótico',cost:0,color:'#8cddff',detail:'Exclusiva do pacote Tempestade',base:'galaxy',filter:'hue-rotate(105deg) saturate(1.9) contrast(1.1)',packOnly:true},
  {id:'chaos-magma',label:'Magma Selvagem',cost:0,color:'#ff855b',detail:'Exclusiva do pacote Magma',base:'sunset',filter:'sepia(.32) saturate(2.4) contrast(1.12)',packOnly:true},
  {id:'chaos-eclipse',label:'Eclipse Cósmico',cost:0,color:'#aa92ff',detail:'Exclusiva do pacote Eclipse',base:'galaxy',filter:'brightness(.69) hue-rotate(32deg) saturate(1.85)',packOnly:true}
 ]);
 const ACCESSORIES=Object.freeze([
  {id:'none',label:'Sem acessório',emoji:'✓',cost:0,detail:'Visual original'},
  {id:'scarf',label:'Cachecol',emoji:'🧣',cost:0,detail:'Estilo aventureiro'},
  {id:'goggles',label:'Óculos',emoji:'🥽',cost:0,detail:'Explorador'},
  {id:'flower',label:'Flor',emoji:'🌸',cost:0,detail:'Primavera'},
  {id:'cap',label:'Boné',emoji:'🧢',cost:0,detail:'Esportivo'},
  {id:'bandana',label:'Bandana',emoji:'🎗️',cost:160,detail:'Faixa de campeão'},
  {id:'headphones',label:'Fone gamer',emoji:'🎧',cost:340,detail:'Música da aventura'},
  {id:'crown',label:'Coroa',emoji:'👑',cost:790,detail:'Estilo real'},
  {id:'pirate',label:'Chapéu pirata',emoji:'🏴‍☠️',cost:1150,detail:'Rei dos sete mares'},
  {id:'halo',label:'Auréola',emoji:'🌟',cost:1650,detail:'Luz lendária'},
  {id:'wings',label:'Asas pequenas',emoji:'🪽',cost:2200,detail:'Asas decorativas'},
  {id:'storm-visor',label:'Visor Trovoada',emoji:'⚡',cost:0,detail:'Parte do pacote Tempestade',packOnly:true},
  {id:'magma-helm',label:'Capacete Magma',emoji:'🌋',cost:0,detail:'Parte do pacote Magma',packOnly:true},
  {id:'void-crown',label:'Coroa Eclipse',emoji:'🌘',cost:0,detail:'Parte do pacote Eclipse',packOnly:true}
 ]);
 const MOUNTS=Object.freeze([
  {id:'none',label:'A pé',emoji:'🚶',cost:0,detail:'Sem montaria'},
  {id:'turtle',label:'Tartaruga Estelar',emoji:'🐢',cost:2500,detail:'Casco luminoso · corrida na campanha'},
  {id:'wolf',label:'Lobo Polar',emoji:'🐺',cost:5200,detail:'Companheiro das neves · corrida na campanha'},
  {id:'griffin',label:'Grifo Dourado',emoji:'🦅',cost:8900,detail:'Montaria lendária · corrida na campanha'},
  {id:'dragon',label:'Dragão Rubi',emoji:'🐉',cost:15000,detail:'A mais rara da loja · corrida na campanha'},
  {id:'storm-wolf',label:'Lobo Tempestade',emoji:'🐺',cost:0,detail:'Montaria especial do pacote Tempestade',packOnly:true},
  {id:'lava-dragon',label:'Dragão Magma',emoji:'🐲',cost:0,detail:'Montaria especial do pacote Magma',packOnly:true},
  {id:'void-griffin',label:'Grifo Eclipse',emoji:'🦅',cost:0,detail:'Montaria especial do pacote Eclipse',packOnly:true}
 ]);
 const CHAOS_TRAILS=Object.freeze([
  {id:'chaos-sparks',label:'Rastro Relâmpago',emoji:'⚡',detail:'Faíscas azuis',packOnly:true},
  {id:'chaos-flame',label:'Rastro Magma',emoji:'🔥',detail:'Brasas laranjas',packOnly:true},
  {id:'chaos-runes',label:'Rastro Eclipse',emoji:'🌘',detail:'Símbolos violetas',packOnly:true}
 ]);
 const PACKS=Object.freeze([
  {id:'storm',label:'Pacote Tempestade',emoji:'🌩️',cost:4200,skin:'chaos-storm',accessory:'storm-visor',mount:'storm-wolf',trail:'chaos-sparks',detail:'Skin, visor, lobo elétrico e rastro azul'},
  {id:'magma',label:'Pacote Magma',emoji:'🌋',cost:7800,skin:'chaos-magma',accessory:'magma-helm',mount:'lava-dragon',trail:'chaos-flame',detail:'Skin, capacete, dragão e brasas'},
  {id:'eclipse',label:'Pacote Eclipse',emoji:'🌘',cost:12500,skin:'chaos-eclipse',accessory:'void-crown',mount:'void-griffin',trail:'chaos-runes',detail:'Skin, coroa, grifo sombrio e rastro violeta'}
 ]);
 const get=(group,id)=>group.find(v=>v.id===id)||null;
 const valid=(group,id)=>!!get(group,id);
 const BASE_SKIN=id=>get(SKINS,id)?.base||'classic';
 const FILTER_SKIN=id=>get(SKINS,id)?.filter||'none';
 return Object.freeze({SKINS,ACCESSORIES,MOUNTS,CHAOS_TRAILS,PACKS,get,valid,BASE_SKIN,FILTER_SKIN});
});

;

/* --- mascot-builder.js --- */
/* VYRON original modular arcade mascots, drawn as vectors rather than copied sprites. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaMascots=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const OPTIONS=Object.freeze({helmet:['round','crest','antenna'],eyes:['dots','visor','happy'],gloves:['cream','copper','aqua']});
 const LABELS={helmet:{round:'Capacete redondo',crest:'Crista aventureira',antenna:'Antena estrela'},eyes:{dots:'Olhos clássicos',visor:'Visor futurista',happy:'Olhar alegre'},gloves:{cream:'Luvas claras',copper:'Luvas laranja',aqua:'Luvas turquesa'}};
 const SKINS={classic:'#ffcd75',mint:'#79e2ba',sunset:'#ff9280',galaxy:'#ab9cff',gold:'#ffe67e'};
 function normalize(parts){const p=parts&&typeof parts==='object'&&!Array.isArray(parts)?parts:{};return {helmet:OPTIONS.helmet.includes(p.helmet)?p.helmet:'round',eyes:OPTIONS.eyes.includes(p.eyes)?p.eyes:'dots',gloves:OPTIONS.gloves.includes(p.gloves)?p.gloves:'cream'};}
 function draw(ctx,parts={},skin='classic',facing='down',frame=0,t=0){
  const p=normalize(parts),coat=SKINS[skin]||SKINS.classic,back=facing==='up',side=facing==='left'||facing==='right',glove={cream:'#faf0d9',copper:'#eaa66b',aqua:'#67e7e7'}[p.gloves];
  ctx.save();ctx.lineCap='round';ctx.lineJoin='round';ctx.strokeStyle='#28344a';ctx.lineWidth=2;
  const bounce=Math.abs(Math.sin(t*9+frame))*((frame|0)===0?0:1.1);ctx.translate(0,-bounce);
  const ellipse=(x,y,rx,ry,color)=>{ctx.fillStyle=color;ctx.beginPath();ctx.ellipse(x,y,rx,ry,0,0,Math.PI*2);ctx.fill();ctx.stroke();};
  // Small booted legs and gloves, original rounded arcade silhouette.
  ellipse(-10,17,8,6,'#43475e');ellipse(10,17,8,6,'#43475e');
  ellipse(0,5,16,18,coat);
  ctx.fillStyle='#fff3d8';ctx.beginPath();ctx.ellipse(0,8,10,11,0,0,Math.PI*2);ctx.fill();
  ellipse(-18,3,6,7,glove);ellipse(18,3,6,7,glove);
  // Helmet and optional custom silhouette.
  ellipse(0,-17,22,21,coat);
  ctx.strokeStyle='#fff9d6';ctx.lineWidth=2.2;ctx.beginPath();ctx.arc(-3,-20,14,Math.PI*1.15,Math.PI*1.74);ctx.stroke();
  ctx.strokeStyle='#28344a';ctx.lineWidth=2;
  if(p.helmet==='crest'){
   ctx.fillStyle='#f57c6b';ctx.beginPath();ctx.moveTo(-7,-36);ctx.lineTo(-2,-50);ctx.lineTo(6,-39);ctx.lineTo(15,-43);ctx.lineTo(11,-33);ctx.closePath();ctx.fill();ctx.stroke();
  }else if(p.helmet==='antenna'){
   ctx.beginPath();ctx.moveTo(0,-35);ctx.lineTo(0,-47);ctx.stroke();
   ctx.fillStyle='#ffe6a3';ctx.beginPath();for(let i=0;i<10;i++){const a=-Math.PI/2+i*Math.PI/5,r=i%2?3:7;ctx.lineTo(Math.cos(a)*r, -49+Math.sin(a)*r);}ctx.closePath();ctx.fill();ctx.stroke();
  }else{ctx.fillStyle='#f8eee0';ctx.beginPath();ctx.ellipse(0,-36,8,3,0,0,Math.PI*2);ctx.fill();}
  ctx.fillStyle='#f8f9ff';ctx.strokeStyle='#28344a';ctx.lineWidth=2;
  if(side){
    const dir=facing==='right'?1:-1;
    ctx.fillStyle='#fff5d9';ctx.beginPath();ctx.ellipse(dir*17,-16,7,5,0,0,Math.PI*2);ctx.fill();ctx.stroke();
    ctx.fillStyle='#273449';ctx.beginPath();ctx.ellipse(dir*11,-20,3,5,0,0,Math.PI*2);ctx.fill();
    ctx.fillStyle='#f8f8ff';ctx.beginPath();ctx.arc(dir*11,-22,1.5,0,Math.PI*2);ctx.fill();
    ctx.fillStyle='#554056';ctx.beginPath();ctx.arc(dir*22,-15,2,0,Math.PI*2);ctx.fill();
    if(p.eyes==='visor'){ctx.strokeStyle='#92edf9';ctx.lineWidth=3;ctx.beginPath();ctx.moveTo(dir*4,-25);ctx.lineTo(dir*17,-25);ctx.stroke();}
   }else if(!back){
   if(p.eyes==='visor'){
    ctx.fillStyle='#283c63';ctx.beginPath();ctx.roundRect(-16,-24,32,13,6);ctx.fill();ctx.stroke();ctx.strokeStyle='#91e9ef';ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(-11,-20);ctx.lineTo(9,-20);ctx.stroke();
   }else if(p.eyes==='happy'){
    ctx.beginPath();ctx.arc(-8,-19,5,.15,Math.PI-.15);ctx.arc(8,-19,5,.15,Math.PI-.15);ctx.stroke();
   }else{
    ctx.fillStyle='#2a334b';ctx.beginPath();ctx.ellipse(-8,-18,3.6,5,0,0,Math.PI*2);ctx.ellipse(8,-18,3.6,5,0,0,Math.PI*2);ctx.fill();
    ctx.fillStyle='#ffffff';ctx.beginPath();ctx.arc(-9,-20,1.3,0,Math.PI*2);ctx.arc(7,-20,1.3,0,Math.PI*2);ctx.fill();
   }
   ctx.strokeStyle='#aa6b6a';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,-10,3,.17,Math.PI-.17);ctx.stroke();
  }else{ctx.fillStyle='#e8a96d';ctx.fillRect(-10,-19,20,6);}
  if(side){ctx.fillStyle='#ffe6be';ctx.beginPath();ctx.arc(facing==='left'?-21:21,-16,4.5,0,Math.PI*2);ctx.fill();ctx.stroke();}
  ctx.restore();
 }
 function portrait(skin='classic',parts={}){
  if(typeof document==='undefined')return '';
  const c=document.createElement('canvas');c.width=120;c.height=120;
  const ctx=c.getContext('2d');ctx.translate(60,76);ctx.scale(1.5,1.5);draw(ctx,parts,skin,'down',0,0);
  return c.toDataURL('image/png');
 }
 return {OPTIONS,LABELS,SKINS,normalize,draw,portrait};
});

;

/* --- flame-timing.js --- */
/* VYRON 4.1 — animação de chama determinística: 0,6 s (intervalo de 0,5–0,7 s). */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaFlameTiming=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const PREVIOUS=.48,FIXED=.6,MIN=FIXED,MAX=FIXED;
 function duration(){return FIXED;}
 return Object.freeze({PREVIOUS,FIXED,MIN,MAX,duration});
});

;

/* --- blast-rules.js --- */
/* Alpha 2.3.13: authoritative blast tracing against an immutable terrain snapshot.
 * Breakable crates absorb the explosion and never become damaging flame tiles.
 * The snapshot prevents another ray in the same detonation batch from going
 * through a crate that has just been destroyed.
 */
(function(root,factory){
  const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaBlastRules=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const DIRS=[[1,0],[-1,0],[0,1],[0,-1]];
  function trace(terrain,bomb,visit){
    if(!Array.isArray(terrain)||!bomb||typeof visit!=='function')return;
    const origin=terrain[bomb.y]?.[bomb.x];
    if(origin===undefined)return;
    visit(bomb.x,bomb.y,false);
    const range=Math.min(20,Math.max(0,Math.floor(Number(bomb.range)||0)));
    for(const [dx,dy] of DIRS){
      for(let distance=1;distance<=range;distance++){
        const x=bomb.x+dx*distance,y=bomb.y+dy*distance;
        const tile=terrain[y]?.[x];
        if(tile===undefined||tile===1||tile===4||tile===5)break;
        const crate=tile===2||tile===3;
        visit(x,y,crate);
        if(crate)break;
      }
    }
  }
  function snapshot(tiles){return tiles.map(row=>row.slice());}
  // Per-bomb earliest detonation: an existing flame or a neighbour's earlier
  // blast can ignite a frozen bomb immediately. Walls/crates block the chain.
  // This forecast never changes a real bomb or the authoritative game clock.
  function chainTimes(terrain,bombs,now=0,flames=[]){
    if(!Array.isArray(bombs)||!Array.isArray(terrain))return [];
    const pos=new Map(),links=[];
    for(let i=0;i<bombs.length;i++){
      const b=bombs[i],k=b?.x+','+b?.y;
      if(!pos.has(k))pos.set(k,[]);pos.get(k).push(i);
    }
    const times=bombs.map(b=>{
      if(!b)return Infinity;
      const fuse=Number.isFinite(b.fuse)?b.fuse:3;
      const age=Number.isFinite(b.age)?b.age:0;
      const frozen=Number.isFinite(b.frozenUntil)?Math.max(0,b.frozenUntil-now):0;
      return Math.max(0,fuse-age)+frozen;
    });
    const fire=new Set((flames||[]).map(f=>f.x+','+f.y));
    for(let i=0;i<bombs.length;i++){
      const b=bombs[i];if(!b)continue;
      if(fire.has(b.x+','+b.y))times[i]=0;
      const touches=new Set();
      trace(terrain,b,(x,y,crate)=>{
        if(crate)return;
        for(const other of pos.get(x+','+y)||[])if(other!==i)touches.add(other);
      });
      links[i]=[...touches];
    }
    const queue=bombs.map((_,i)=>i),pending=new Set(queue);
    for(let head=0;head<queue.length;head++){
      const i=queue[head];pending.delete(i);
      for(const j of links[i]||[])if(times[i]<times[j]-1e-8){
        times[j]=times[i];if(!pending.has(j)){pending.add(j);queue.push(j);}
      }
    }
    return times;
  }
  function threatMap(terrain,bombs,now=0,flames=[]){
    const map=new Map();
    for(const f of flames||[])map.set(f.x+','+f.y,0);
    const times=chainTimes(terrain,bombs,now,flames);
    for(let i=0;i<times.length;i++){
      if(!Number.isFinite(times[i]))continue;
      trace(terrain,bombs[i],(x,y,crate)=>{
        if(crate)return;
        const k=x+','+y,prior=map.get(k);
        if(prior===undefined||times[i]<prior)map.set(k,times[i]);
      });
    }
    return map;
  }
  return {trace,snapshot,chainTimes,threatMap};
});

;

/* --- bot-stamina.js --- */
/* Alpha 2.3.14: more human, less tireless bot pacing and stamina; pure logic, no frame-rate dependency. */
(function(root,factory){
  const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaBotStamina=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const clamp=(n,low,high)=>Math.max(low,Math.min(high,n));
  const between=(r,low,high)=>low+(high-low)*clamp(Number(r())||0,0,1);
  function init(bot,random=Math.random){
    if(bot.stamina&&Number.isFinite(bot.stamina.energy))return bot.stamina;
    const state={energy:100,phase:'run',phaseLeft:between(random,.85,1.30),
      nextPause:between(random,.85,1.5),previousPhase:'walk'};
    bot.stamina=state;return state;
  }
  function advance(bot,dt,danger=false,random=Math.random){
    const state=init(bot,random),elapsed=clamp(Number(dt)||0,0,.2);
    if(danger){
      // Escape maneuvers always override rest, to prevent unfair bot deaths.
      if(state.phase==='pause'){state.phase='walk';state.phaseLeft=Math.max(state.phaseLeft,.5);}
      state.energy=clamp(state.energy-17*elapsed,0,100);
      bot.aiMoveMode='escape';return {mode:'escape',intervalFactor:.96,energy:state.energy,paused:false};
    }
    state.phaseLeft-=elapsed;
    if(state.phase==='run'){
      state.energy=clamp(state.energy-43*elapsed,0,100);
      if(state.phaseLeft<=0||state.energy<=38){state.phase='walk';state.phaseLeft=between(random,1.65,2.8);state.nextPause=between(random,.5,1.2);}
    }else if(state.phase==='pause'){
      state.energy=clamp(state.energy+20*elapsed,0,100);
      if(state.phaseLeft<=0){state.phase='walk';state.phaseLeft=Math.max(.55,state.nextPause);state.nextPause=between(random,1,1.8);}
    }else{
      state.energy=clamp(state.energy+19*elapsed,0,100);
      state.nextPause-=elapsed;
      if(state.phaseLeft<=0&&state.energy>=62){state.phase='run';state.phaseLeft=between(random,.8,1.25);}
      else if(state.nextPause<=0&&state.phaseLeft>.35){
        state.phase='pause';state.phaseLeft=between(random,.13,.27);state.nextPause=between(random,1.0,1.9);
      }
    }
    bot.aiMoveMode=state.phase;
    const factors={run:.94,walk:1.32,pause:1.45};
    return {mode:state.phase,intervalFactor:factors[state.phase],energy:state.energy,paused:state.phase==='pause'};
  }
  return {init,advance};
});

;

/* --- bot-tactics.js --- */
/* Alpha 2.3.14 — decisões de utilidade esperada e estratégias mistas.
 * Aprende somente com MOVIMENTOS e BOMBAS VISÍVEIS nesta rodada.
 * Não acessa inventário oculto, comandos do jogador ou dados pessoais.
 */
(function(root,factory){
  const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaBotTactics=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const clamp=(n,a,b)=>Math.max(a,Math.min(b,n));
  const levels={
    easy:{vision:5,reaction:[.28,.46],bombCooldown:[2.75,3.65],attackCap:.38},
    normal:{vision:7,reaction:[.20,.34],bombCooldown:[1.65,2.25],attackCap:.64},
    hard:{vision:8,reaction:[.13,.23],bombCooldown:[1.30,1.85],attackCap:.80}
  };
  const level=difficulty=>levels[difficulty]||levels.normal;
  const rnd=(random=Math.random)=>clamp(Number(random())||0,0,1);
  const between=(pair,random)=>pair[0]+(pair[1]-pair[0])*rnd(random);
  const distance=(a,b)=>Math.abs(a.x-b.x)+Math.abs(a.y-b.y);
  const reactionDelay=(difficulty,random=Math.random)=>between(level(difficulty).reaction,random);
  const bombCooldown=(difficulty,random=Math.random)=>between(level(difficulty).bombCooldown,random);
  // Observação limitada: apenas adversários e bombas dentro do raio visual.
  // A memória de partidas não persiste; o modelo se reinicia a cada rodada.
  function observe(previous,bot,opponents,bombs,time,difficulty='normal',visionOverride=null){
    const now=Number.isFinite(time)?time:0;
    const state=previous||{lastTime:-Infinity,aggression:.22,seenBombs:[],opponents:{}};
    const vision=Number.isFinite(visionOverride)&&visionOverride>0?Math.min(14,visionOverride):level(difficulty).vision;
    const visible=(opponents||[]).filter(c=>c&&c.alive!==false&&distance(bot,c)<=vision);
    if(now-state.lastTime>=.23){
      const dt=state.lastTime===-Infinity?.25:clamp(now-state.lastTime,0,2);
      const old=state.opponents||{};const fresh={};
      let observedThreat=0;
      for(const other of visible){
        const id=String(other.id??other.netId??other.name);
        const prev=old[id];const dist=distance(bot,other);
        if(prev){
          if(dist<prev.distance)observedThreat+=.035;
          if(dist<=2)observedThreat+=.028;
        }
        fresh[id]={distance:dist,x:other.x,y:other.y,seenAt:now};
      }
      for(const [id,record] of Object.entries(old)){
        if(!fresh[id]&&now-record.seenAt<2.5)fresh[id]=record;
      }
      const ids=new Set(state.seenBombs||[]);
      for(const bomb of bombs||[]){
        if(!bomb||distance(bot,bomb)>vision)continue;
        if(!visible.some(other=>String(other.id??other.netId??other.name)===String(bomb.owner)))continue;
        const k=String(bomb.id);
        if(!ids.has(k)){ids.add(k);observedThreat+=.17;}
      }
      state.seenBombs=Array.from(ids).slice(-32);
      // Ameaças observadas elevam precaução; sem novos sinais ela diminui.
      state.aggression=clamp((state.aggression||0)*Math.pow(.92,dt*4)+observedThreat,0,1);
      state.opponents=fresh;
      state.lastTime=now;
    }
    const threat=state.aggression;
    // Estratégia mista com melhor resposta aproximada, sem resultados fixos.
    const stance=threat>=.47?'cautious':threat<=.14?'pressure':'balanced';
    return {state,visibleRivals:visible,stance,aggression:threat,vision};
  }
  // Alinhamento real no mesmo corredor: caixas, cristais e paredes
  // bloqueiam o ataque. Não usa informações de itens escondidos.
  function blastLine(tiles,from,target,range=2){
    if(!tiles||!from||!target)return false;
    const d=distance(from,target);
    if(d<1||d>range||from.x!==target.x&&from.y!==target.y)return false;
    const dx=Math.sign(target.x-from.x),dy=Math.sign(target.y-from.y);
    for(let i=1;i<d;i++)if(tiles[from.y+dy*i]?.[from.x+dx*i]!==0)return false;
    return true;
  }
  function expectedAttack({difficulty='normal',distance:dist,aggression=.2,energy=100,
                           ownBombs=0,canEscape=true,range=2,aligned=false,random=Math.random}={}){
    // Vantagem de pressionar o oponente vs custo de expor-se à própria bomba.
    if(!Number.isFinite(dist)||dist>range||dist<1||!canEscape)return {attack:false,probability:0,utility:-Infinity};
    const benefit=1.65+(aligned?.45:0)+(dist===1?.16:0)+(1-clamp(aggression,0,1))*.18;
    const risk=.67+(1-clamp(energy,0,100)/100)*.44+clamp(ownBombs,0,4)*.2;
    const utility=benefit-risk;
    const probability=clamp(utility*.59,0,level(difficulty).attackCap);
    return {attack:rnd(random)<probability,probability,utility};
  }
  // Passo de aproximação: usa somente rivais visíveis e piso permitido.
  // Não lê caixas com itens escondidos nem caminhos fora do campo de visão.
  function pressureStep({tiles,actor,rivals=[],blocked=()=>false,danger=()=>0,history=[]}={}){
    if(!tiles||!actor||!Array.isArray(rivals)||!rivals.length)return null;
    const enemy=rivals.filter(c=>c&&c.alive!==false).sort((a,b)=>distance(actor,a)-distance(actor,b))[0];
    if(!enemy||distance(actor,enemy)>6)return null;
    const initial=distance(actor,enemy);
    let best=null,bestScore=0;
    for(const [dx,dy] of [[1,0],[-1,0],[0,1],[0,-1]]){
      const x=actor.x+dx,y=actor.y+dy;
      if(tiles[y]?.[x]!==0||blocked(x,y)||(x===enemy.x&&y===enemy.y))continue;
      const hazard=Number(danger(x,y))||0;
      if(hazard>=10)continue;
      const next=distance({x,y},enemy);
      const aligned=blastLine(tiles,{x,y},enemy,Math.max(1,Number(actor.range)||2));
      const revisited=history.includes(x+','+y);
      const score=(initial-next)*3+(aligned?1.8:0)-hazard*.4-(revisited?2.2:0);
      if(score>bestScore){bestScore=score;best=[dx,dy];}
    }
    return best;
  }
  return {levels,observe,reactionDelay,bombCooldown,blastLine,expectedAttack,pressureStep};
});

;

/* --- bot-duel.js --- */
/* VYRON 4.8.0 — planejamento tático compartilhado e limitado ao mapa visível.
 * Sem alterar o motor físico, pontuação ou vantagens dos jogadores.
 */
(function(root,factory){
 const api=factory((typeof module==='object'&&module.exports)?require('./blast-rules'):root?.BoomArenaBlastRules);
 if(typeof module==='object'&&module.exports)module.exports=api;
 if(root)root.BoomArenaBotDuel=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(BLAST){
 'use strict';
 const DIRS=[[1,0],[-1,0],[0,1],[0,-1]];
 const key=(x,y)=>x+','+y;
 const distance=(a,b)=>Math.abs(a.x-b.x)+Math.abs(a.y-b.y);
 const clamp=(n,min,max)=>Math.max(min,Math.min(max,n));
 function inBlast(tiles,bomb){
  const hit=new Set();
  BLAST.trace(tiles,bomb,(x,y,crate)=>{if(!crate)hit.add(key(x,y));});
  return hit;
 }
 /** Planeja retirada antes do próprio pavio. Uma casa fora da chama só conta
  * quando pode ser alcançada dentro do tempo disponível e sem bombas/corpos.
  * O primeiro passo serve também para recuar imediatamente após plantar.
  */
 function escapePlan({tiles,actor,range=2,step=.22,fuse=3,delay=.24,
                      bombs=[],characters=[],flames=[],now=0,danger=null}={}){
  if(!Array.isArray(tiles)||!tiles.length||!actor||!BLAST)return null;
  const pace=clamp(Number(step)||.22,.09,1.0);
  const initialFuse=clamp(Number(fuse)||3,.1,10);
  const reserve=clamp(Number(delay)||.24,.10,.8);
  if(tiles[actor.y]?.[actor.x]!==0)return null;
  const center={x:actor.x,y:actor.y,range:clamp(Math.floor(range),1,12)};
  // Uma bomba nova pode explodir antes do pavio por uma corrente existente.
  const chain=BLAST.chainTimes(tiles,[...bombs,{...center,age:0,fuse:initialFuse}],now,flames);
  const seconds=Math.max(0,Math.min(initialFuse,chain.at(-1)??initialFuse));
  const depthLimit=Math.min(8,Math.floor((seconds-reserve)/pace));
  if(depthLimit<1)return null;
  const unsafe=inBlast(tiles,center);
  const occupied=new Set((bombs||[]).filter(b=>b).map(b=>key(b.x,b.y)));
  for(const c of characters||[])if(c&&c!==actor&&c.alive!==false&&!(c.x===actor.x&&c.y===actor.y))occupied.add(key(c.x,c.y));
  const threats=BLAST.threatMap(tiles,bombs,now,flames);
  const seen=new Set([key(actor.x,actor.y)]),queue=[{x:actor.x,y:actor.y,depth:0,first:null}];
  let best=null,score=-Infinity;
  for(let i=0;i<queue.length&&i<115;i++){
   const node=queue[i],arrival=node.depth*pace;
   if(node.first&&!unsafe.has(key(node.x,node.y))){
    const t=threats.get(key(node.x,node.y));
    if(t===undefined||t>seconds+.4){
     const exits=DIRS.reduce((n,[dx,dy])=>n+Number(tiles[node.y+dy]?.[node.x+dx]===0&&!occupied.has(key(node.x+dx,node.y+dy))),0);
     const quality=30-node.depth*3+Math.min(exits,3)*1.1;
     if(quality>score){score=quality;best={first:node.first,depth:node.depth,arrival,margin:seconds-arrival-reserve,x:node.x,y:node.y};}
    }
   }
   if(node.depth>=depthLimit)continue;
   for(const dir of DIRS){
    const x=node.x+dir[0],y=node.y+dir[1],k=key(x,y),next=(node.depth+1)*pace;
    if(seen.has(k)||tiles[y]?.[x]!==0||occupied.has(k))continue;
    const time=threats.get(k);
    if(time!==undefined&&time<=next+.22)continue;
    if(typeof danger==='function'&&Number(danger(x,y,next))>=12)continue;
    seen.add(k);queue.push({x,y,depth:node.depth+1,first:node.first||dir});
   }
  }
  return best;
 }
 /** Seleciona somente uma casa adjacente que dê linha de ataque REAL,
  * preferindo cobertura e rivais com menos rotas livres de saída.
  * Nunca escolhe o quadrado do rival ou um ataque sem fuga prevista.
  */
 function flankStep({tiles,actor,rivals=[],blocked=()=>false,danger=()=>0,
                     history=[],range=2,canEscapeAt=()=>true,maxVision=7}={}){
  if(!Array.isArray(tiles)||!actor||!Array.isArray(rivals))return null;
  const targets=rivals.filter(c=>c?.alive!==false&&c&&distance(actor,c)<=maxVision);
  if(!targets.length)return null;
  const attackRange=clamp(Math.floor(range),1,12);
  // Se já tem alvo em linha e alcance, atacar tem prioridade ao flanqueamento.
  if(targets.some(enemy=>aligned(tiles,actor,enemy,attackRange)))return null;
  let best=null,bestScore=-Infinity;
  for(const dir of DIRS){
   const x=actor.x+dir[0],y=actor.y+dir[1],p={x,y};
   if(tiles[y]?.[x]!==0||blocked(x,y)||Number(danger(x,y))>=10||
      !canEscapeAt(x,y))continue;
   for(const enemy of targets){
    if(!aligned(tiles,p,enemy,attackRange))continue;
    const exits=DIRS.reduce((n,[dx,dy])=>n+Number(tiles[enemy.y+dy]?.[enemy.x+dx]===0),0);
    const score=20-distance(p,enemy)*1.1+(4-exits)*1.7-
      (history.includes(key(x,y))?5:0)-Math.max(0,Number(danger(x,y))||0)*.65;
    if(score>bestScore){bestScore=score;best={dir,enemy,score};}
   }
  }
  return best;
 }
 function aligned(tiles,from,to,range){
  const d=distance(from,to);
  if(!d||d>range||(from.x!==to.x&&from.y!==to.y))return false;
  const dx=Math.sign(to.x-from.x),dy=Math.sign(to.y-from.y);
  for(let n=1;n<d;n++)if(tiles[from.y+n*dy]?.[from.x+n*dx]!==0)return false;
  return true;
 }
 return {escapePlan,flankStep,aligned};
});

;

/* --- arena-gimmicks.js --- */
/* Alpha 2.3.12 — deterministic, cheap arcade tiles; the server owns gameplay. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaGimmicks=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const MAP_KIND={forest:'spring',desert:'wind',frost:'ice',neon:'boost',amazonia:'spring',caatinga:'wind',cerrado:'boost',pantanal:'ice',mataatlantica:'spring',pampas:'wind'};
 const NAMES={spring:'Cogumelo saltador',wind:'Rajada de vento',ice:'Pista de gelo',boost:'Piso turbo'};
 function create(tiles,map,spawns=[],portals=[]){
  const kind=MAP_KIND[map];if(!kind||!Array.isArray(tiles)||!tiles.length)return [];
  const rows=tiles.length,cols=tiles[0].length,occupied=new Set(portals.map(p=>p.x+','+p.y)),result=[];
  const eligible=[];
  for(let y=2;y<rows-2;y++)for(let x=2;x<cols-2;x++){
   if(tiles[y][x]!==0||occupied.has(x+','+y))continue;
   if(spawns.some(([sx,sy])=>Math.abs(sx-x)+Math.abs(sy-y)<4))continue;
   eligible.push({x,y,kind});
   if((x*17+y*23+(map.length*3))%37!==0)continue;
   result.push({x,y,kind});if(result.length>=Math.min(14,Math.ceil(cols*rows/60)))return result;
  }
  if(!result.length&&eligible.length)return [eligible[Math.floor(eligible.length/2)]];
  return result;
 }
 function at(features,x,y){return (features||[]).find(f=>f.x===x&&f.y===y)||null;}
 function apply(world,player,dx,dy,free){
  // Portal takes precedence if maps or portals change at runtime (editor/test fixture).
  if(world?.portals?.some(p=>p.x===player.x&&p.y===player.y))return null;
  const found=at(world?.gimmicks,player.x,player.y);
  if(!found)return null;
  const id=player.x+','+player.y;
  if(player.lastGimmick===id)return null;
  player.lastGimmick=id;
  if(found.kind==='boost'){
   player.speedPadUntil=world.time+2.5;
   return {kind:'boost',x:player.x,y:player.y};
  }
  if(typeof free==='function'&&free(player.x+dx,player.y+dy)){
   player.x+=dx;player.y+=dy;
   return {kind:found.kind,x:player.x,y:player.y};
  }
  return {kind:found.kind,x:player.x,y:player.y,blocked:true};
 }
 function stepTime(player,time){return (player?.speedPadUntil||0)>time?Math.max(.075,player.step*.76):player.step;}
 return {MAP_KIND,NAMES,create,at,apply,stepTime};
});

;

/* --- sprites.js --- */
/* VYRON HD sprite atlases: 4 directions × 4 frames. v7.53: atlas leve (288 px = 72 px por quadro, 128 cores); o tamanho do quadro sai da própria imagem (aceita 384 px também). */
(() => {
 'use strict';
 const ANIMALS=new Set(['hamster','rabbit','fox','cat']);
 const SKINS=new Set(['classic','mint','sunset','galaxy','gold']);
 const CATALOG=window.BoomArenaShopCatalog;
 const DIRECTION={down:0,left:1,right:2,up:3};
 const SIZE=96,cache=new Map();
 function id(animal,skin){const base=CATALOG?.BASE_SKIN(skin)||skin;return (ANIMALS.has(animal)?animal:'hamster')+'-'+(SKINS.has(base)?base:'classic');}
 function url(animal,skin){const k=id(animal,skin);return window.__BOOM_EMBEDDED_SPRITES?.[k]||'assets/sprites-hd/'+k+'.png?v=2324';}
 function get(animal,skin){
  const k=id(animal,skin);
  if(!cache.has(k)){
   const img=new Image();const entry={img,loaded:false,failed:false};cache.set(k,entry);
   img.onload=()=>{entry.loaded=img.naturalWidth>=128&&img.naturalWidth===img.naturalHeight&&img.naturalWidth%4===0;entry.failed=!entry.loaded;};
   img.onerror=()=>{entry.failed=true;};
   img.src=url(animal,skin);
  }
  return cache.get(k);
 }
 function ready(animal,skin){return get(animal,skin).loaded;}
 function draw(ctx,animal,skin,direction,frame,x,y,size=58){
  const entry=get(animal,skin);
  if(!entry.loaded)return false;
  const row=DIRECTION[direction]??0,column=Math.max(0,Math.min(3,Math.floor(frame)||0));
  ctx.save();if(CATALOG)ctx.filter=CATALOG.FILTER_SKIN(skin);const fs=entry.img.naturalWidth/4;ctx.drawImage(entry.img,column*fs,row*fs,fs,fs,x,y,size,size);ctx.restore();return true;
 }
 function requestedCount(){return cache.size;}
 function loadedCount(){return [...cache.values()].filter(item=>item.loaded).length;}
 window.BoomArenaSprites={url,ready,draw,loadedCount,requestedCount,FRAME_SIZE:SIZE,DIRECTIONS:Object.keys(DIRECTION)};
})();

;

/* --- effects.js --- */
/* VYRON Boom Arena 2.2.5 — visual-only arcade effects; no gameplay authority. */
(() => {
  'use strict';
  const PALETTE={fire:'#ff9e50',bomb:'#aa9bff',speed:'#74ebff',shield:'#64ffd4',slide:'#ffd07b',dash:'#f4a3ff',remote:'#ff7eaf',portal:'#83f6ff',victory:'#ffe37e',eliminate:'#b4c8ff',crush:'#ffe2a4',plant:'#f6d2a1',explode:'#ffac65',crate:'#deb077',armor:'#b9e9ff'};
  const ACTIVE_LIMIT=90,PARTICLE_LIMIT=260;
  const REDUCED=typeof matchMedia==='function'&&matchMedia('(prefers-reduced-motion: reduce)').matches;
  const SMALL=typeof matchMedia==='function'&&matchMedia('(max-width: 680px)').matches;
  let quality='auto';
  const particleFactor=()=>REDUCED?.15:quality==='low'?.12:quality==='high'?1:(SMALL?.55:1);
  const rand=(a,b)=>a+Math.random()*(b-a);
  const color=(kind,power)=>PALETTE[power]||PALETTE[kind]||'#ffffff';
  function create(){
    let effects=[],particles=[],clock=0;
    function reset(){effects=[];particles=[];clock=0;}
    function emit(kind,x,y,options={}){
      if(!['plant','pickup','shield','eliminate','explode','crate','armor','victory','dash','remote','portal','crush'].includes(kind))return false;
      if(!Number.isFinite(x)||!Number.isFinite(y))return false;
      const duration={plant:.42,pickup:.78,shield:.6,eliminate:1.05,explode:.65,crate:.48,armor:.55,victory:3,dash:.38,remote:.55,portal:.78,crush:.46}[kind];
      const fx={kind,x,y,actor:options.actor??null,power:options.power||null,age:0,duration};
      effects.push(fx);if(effects.length>ACTIVE_LIMIT)effects.shift();
      const amount={plant:9,pickup:22,shield:12,eliminate:28,explode:24,crate:10,armor:16,victory:100,dash:18,remote:15,portal:29,crush:8}[kind];
      const count=Math.round(amount*particleFactor());
      const tint=color(kind,options.power);
      for(let i=0;i<count;i++){
        const angle=rand(-Math.PI,Math.PI),speed=rand(35,kind==='victory'?185:145);
        const p={x:(x+.5)*48,y:(y+.5)*48-10,vx:Math.cos(angle)*speed,vy:Math.sin(angle)*speed-(kind==='victory'?80:35),gravity:kind==='victory'?100:180,life:0,ttl:rand(.35,kind==='victory'?2.2:.95),size:rand(2,kind==='victory'?6:4.8),tint:Math.random()<.23?'#fff8d7':tint,spin:rand(0,6),square:kind==='victory'||Math.random()<.24};
        if(kind==='victory'){p.x+=rand(-60,60);p.y-=rand(0,65);}
        particles.push(p);
      }
      const max=quality==='low'?45:PARTICLE_LIMIT;if(particles.length>max)particles.splice(0,particles.length-max);
      return true;
    }
    function update(dt){
      dt=Math.min(.05,Math.max(0,Number.isFinite(dt)?dt:0));clock+=dt;
      for(const fx of effects)fx.age+=dt;
      effects=effects.filter(fx=>fx.age<fx.duration);
      for(const p of particles){p.x+=p.vx*dt;p.y+=p.vy*dt;p.vy+=p.gravity*dt;p.vx*=Math.exp(-dt*.7);p.life+=dt;p.spin+=dt*5;}
      particles=particles.filter(p=>p.life<p.ttl);
    }
    function pose(actor){
      if(actor===null||actor===undefined)return null;
      const fx=[...effects].reverse().find(f=>f.actor===actor&&['plant','pickup','eliminate','victory','shield','dash','remote','portal','crush'].includes(f.kind));
      if(!fx)return null;
      const progress=Math.min(1,fx.age/fx.duration);
      return {kind:fx.kind,progress,age:fx.age};
    }
    function world(ctx,tile=48,layer='over'){
      ctx.save();
      for(const fx of effects){
        if(layer==='under'&&!['pickup','shield','plant','victory','dash','portal'].includes(fx.kind))continue;
        if(layer==='over'&&['pickup','shield','plant','victory','dash','portal'].includes(fx.kind))continue;
        const progress=Math.min(1,fx.age/fx.duration),fade=1-progress;
        const cx=(fx.x+.5)*tile,cy=(fx.y+.5)*tile;
        ctx.save();ctx.translate(cx,cy);ctx.globalAlpha=fade;
        const c=color(fx.kind,fx.power);
        if(fx.kind==='plant'){
          ctx.strokeStyle=c;ctx.lineWidth=3;ctx.beginPath();ctx.ellipse(0,13,8+progress*21,5+progress*6,0,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='pickup'||fx.kind==='shield'){
          ctx.strokeStyle=c;ctx.lineWidth=3.5-progress*2;
          ctx.beginPath();ctx.arc(0,-6,10+progress*32,0,Math.PI*2);ctx.stroke();
          ctx.beginPath();ctx.arc(0,-6,25-progress*7,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='dash'){
          ctx.strokeStyle=c;ctx.lineWidth=5*(1-progress)+1;ctx.beginPath();ctx.ellipse(0,6,7+progress*26,3+progress*12,0,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='portal'){
          ctx.strokeStyle=c;ctx.lineWidth=4*(1-progress)+1;ctx.beginPath();ctx.arc(0,0,7+progress*30,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='remote'){
          ctx.strokeStyle=c;ctx.lineWidth=4;ctx.beginPath();ctx.arc(0,0,12+progress*17,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='victory'){
          ctx.strokeStyle='#ffea88';ctx.lineWidth=3;ctx.beginPath();ctx.ellipse(0,17,18+progress*35,7+progress*16,0,0,Math.PI*2);ctx.stroke();
          if(!REDUCED){ctx.globalAlpha=.20*fade;ctx.fillStyle='#ffe795';ctx.beginPath();ctx.moveTo(-26,23);ctx.lineTo(0,-110);ctx.lineTo(26,23);ctx.fill();}
        }else if(fx.kind==='explode'){
          ctx.strokeStyle='#ffdcb0';ctx.lineWidth=5*(1-progress)+1;ctx.beginPath();ctx.arc(0,0,4+progress*31,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='crush'){
          ctx.strokeStyle='#fff1be';ctx.lineWidth=3*(1-progress)+.7;ctx.beginPath();ctx.arc(0,-6,5+progress*20,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='eliminate'){
          ctx.strokeStyle='#cfbbff';ctx.lineWidth=4;ctx.beginPath();ctx.arc(0,-9,12+progress*28,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='armor'){
          ctx.strokeStyle='#b9e9ff';ctx.lineWidth=4*(1-progress)+1;ctx.beginPath();ctx.arc(0,0,10+progress*22,0,Math.PI*2);ctx.stroke();
        }else if(fx.kind==='crate'){
          ctx.strokeStyle='#e4c79b';ctx.lineWidth=2;ctx.beginPath();ctx.arc(0,0,6+progress*18,0,Math.PI*2);ctx.stroke();
        }
        ctx.restore();
      }
      if(layer==='over')for(const p of particles){
        const a=Math.max(0,1-p.life/p.ttl);ctx.globalAlpha=a;ctx.fillStyle=p.tint;
        ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.spin);
        if(p.square)ctx.fillRect(-p.size/2,-p.size/2,p.size,p.size);
        else{ctx.beginPath();ctx.arc(0,0,p.size*(.6+.4*a),0,Math.PI*2);ctx.fill();}
        ctx.restore();
      }
      ctx.restore();
    }
    function status(){return {effects:effects.length,particles:particles.length,kinds:effects.map(e=>e.kind)};}
    function setQuality(mode){quality=['auto','high','low'].includes(mode)?mode:'auto';if(quality==='low'&&particles.length>45)particles=particles.slice(-45);}
    return {emit,update,pose,world,reset,status,setQuality};
  }
  window.BoomArenaFX={create,REDUCED};
})();

;

/* --- progression.js --- */
/* VYRON 4.0 — non-monetary solo milestones; server achievements stay authoritative online. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaProgression=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const CHALLENGES=Object.freeze([
  {id:'debut',label:'Primeira aventura',hint:'Conclua 1 partida',icon:'🎮',target:1,field:'played'},
  {id:'explorer',label:'Explorador',hint:'Dispute 10 partidas',icon:'🧭',target:10,field:'played'},
  {id:'champion',label:'Primeiro troféu',hint:'Vença 1 partida',icon:'🏆',target:1,field:'wins'},
  {id:'hero',label:'Lenda da arena',hint:'Vença 15 partidas',icon:'⭐',target:15,field:'wins'},
  {id:'bomber',label:'Bom de bomba',hint:'Consiga 10 eliminações',icon:'💥',target:10,field:'kills'}
 ]);
 function milestones(profile={}){
  return CHALLENGES.map(c=>{
   const raw=Number(profile[c.field]);const value=Number.isFinite(raw)?Math.max(0,Math.floor(raw)):0;
   return {...c,progress:Math.min(value,c.target),complete:value>=c.target};
  });
 }
 return Object.freeze({CHALLENGES,milestones});
});

;

/* --- cosmetics.js --- */
/* Alpha 2.2 — coleção cosmética e progresso local. Nenhuma skin melhora os atributos. */
(() => {
 'use strict';
 const $ = id => document.getElementById(id);
 const STORAGE='vyron-boom-profile-v21';
 const MASCOTS=window.BoomArenaMascots;
 const CATALOG=window.BoomArenaShopCatalog;
 const ANIMALS=[
  {id:'hamster',label:'Hamster',emoji:'🐹',detail:'O clássico aventureiro'},
  {id:'rabbit',label:'Coelho',emoji:'🐰',detail:'Orelhas de campeão'},
  {id:'fox',label:'Raposa',emoji:'🦊',detail:'Astúcia na arena'},
  {id:'cat',label:'Gatinho',emoji:'🐱',detail:'Patinhas ágeis'},
  {id:'mascot',label:'Mascote Arcade',emoji:'🤖',detail:'Monte capacete, visor e luvas!'}
 ];
 const SKINS=CATALOG.SKINS;
 const TRAILS=[{id:'normal',label:'Pegadas suaves',emoji:'🐾',detail:'Pegadas clássicas discretas'},{id:'stars',label:'Estrelinhas',emoji:'⭐',detail:'Brilho dourado nos passos'},{id:'bubbles',label:'Bolhas',emoji:'🫧',detail:'Bolhinhas azuladas'},{id:'sparks',label:'Faíscas',emoji:'✨',detail:'Rastros energéticos'},{id:'leaves',label:'Folhinhas',emoji:'🍃',detail:'Rastro de folhas verdes'},...CATALOG.CHAOS_TRAILS];
 const PACKS=CATALOG.PACKS;
 const ACCESSORIES=CATALOG.ACCESSORIES;
 const MOUNTS=CATALOG.MOUNTS;
 const PROGRESS=window.BoomArenaProgression;
 const ANIMAL_SET=new Set(ANIMALS.map(v=>v.id)),SKIN_SET=new Set(SKINS.map(v=>v.id));
 const ACCESSORY_SET=new Set(ACCESSORIES.map(v=>v.id)),MOUNT_SET=new Set(MOUNTS.map(v=>v.id)),TRAIL_SET=new Set(TRAILS.map(v=>v.id));
 const normalizeName=s=>String(s||'').replace(/[<>\x00-\x1f]/g,'').trim().replace(/\s+/g,' ').slice(0,16)||'Visitante';
 const clamp=(value,max)=>Math.min(max,Math.max(0,Number.isFinite(Number(value))?Math.floor(Number(value)):0));
 const safeLoad=()=>{try{return JSON.parse(localStorage.getItem(STORAGE)||'null');}catch(_){return null;}};
 const raw=safeLoad()||{};
 let state={
  name:normalizeName(raw.name||readPreviousName()),
  animal:ANIMAL_SET.has(raw.animal)?raw.animal:'hamster',
  skin:SKIN_SET.has(raw.skin)?raw.skin:'classic',
  accessory:ACCESSORY_SET.has(raw.accessory)?raw.accessory:'none',trail:TRAIL_SET.has(raw.trail)?raw.trail:'normal',mount:MOUNT_SET.has(raw.mount)?raw.mount:'none',mascotParts:MASCOTS.normalize(raw.mascotParts),
  unlocked:Array.isArray(raw.unlocked)?raw.unlocked.filter(x=>SKIN_SET.has(x)):['classic'],
  unlockedAccessories:Array.isArray(raw.unlockedAccessories)?raw.unlockedAccessories.filter(x=>ACCESSORY_SET.has(x)):ACCESSORIES.filter(x=>x.cost===0&&!x.packOnly).map(x=>x.id),
  unlockedMounts:Array.isArray(raw.unlockedMounts)?raw.unlockedMounts.filter(x=>MOUNT_SET.has(x)):['none'],
  unlockedTrails:Array.isArray(raw.unlockedTrails)?raw.unlockedTrails.filter(x=>TRAIL_SET.has(x)):['normal','stars','bubbles','sparks','leaves'],
  unlockedPacks:Array.isArray(raw.unlockedPacks)?raw.unlockedPacks.filter(x=>PACKS.some(p=>p.id===x)):[],
  coins:clamp(raw.coins,1000000),earned:clamp(raw.earned,100000000),
  played:clamp(raw.played,1000000),wins:clamp(raw.wins??readPreviousWins(),1000000),kills:clamp(raw.kills,1000000),xp:clamp(raw.xp,100000000),
  claimed:Array.isArray(raw.claimed)?raw.claimed.filter(x=>typeof x==='string'&&x.length<=64).slice(-100):[]
 };
 if(!state.unlocked.includes('classic'))state.unlocked.unshift('classic');
 if(!state.unlocked.includes(state.skin))state.skin='classic';
 if(!state.unlockedAccessories.includes(state.accessory)&&CATALOG.get(ACCESSORIES,state.accessory)?.cost>0)state.accessory='none';
 if(!state.unlockedMounts.includes(state.mount))state.mount='none';
 let tab='animals', lastFocus=null,shopPaused=false,cloud=null,tryOn=null;
 const active=()=>cloud||state;
 function readPreviousName(){try{return localStorage.getItem('vyron-player-name')||'Visitante';}catch(_){return 'Visitante';}}
 function readPreviousWins(){try{return localStorage.getItem('vyron-boom-wins')||'0';}catch(_){return '0';}}
 function save(){try{localStorage.setItem(STORAGE,JSON.stringify(state));}catch(_){} refresh();}
 function level(){return 1+Math.floor(state.xp/250);}
 function notify(){window.dispatchEvent(new CustomEvent('boom:appearance', {detail:getSelection()}));}
 function getSelection(){const p=active();return {animal:p.animal,skin:p.skin,accessory:ACCESSORY_SET.has(p.accessory)?p.accessory:'none',trail:TRAIL_SET.has(p.trail)?p.trail:'normal',mount:MOUNT_SET.has(p.mount)?p.mount:'none',mascotParts:MASCOTS.normalize(p.mascotParts)};}
 function getPreviewSelection(){if(tryOn?.field==='pack'){const {skin,mount,accessory,trail}=tryOn.item;return {...getSelection(),skin,mount,accessory,trail};}return tryOn?{...getSelection(),[tryOn.field]:tryOn.item.id}:getSelection();}
 function getProfile(){const p=active();return {...p,unlocked:[...p.unlocked],unlockedAccessories:[...(p.unlockedAccessories||[])],unlockedMounts:[...(p.unlockedMounts||[])],unlockedTrails:[...(p.unlockedTrails||[])],unlockedPacks:[...(p.unlockedPacks||[])],level:cloud?cloud.level:level()};}
 function setCloudProfile(profile){cloud=profile||null;tryOn=null;refresh();notify();}
 function status(text){if($('shopMessage'))$('shopMessage').textContent=text;}
 function syncDisplay(){
  const p=active();
  const animal=ANIMALS.find(a=>a.id===p.animal),skin=SKINS.find(s=>s.id===p.skin);
  $('coinCount').textContent=p.coins.toLocaleString('pt-BR');
  $('heroName').textContent=animal.label+' Hero';
  const portrait=p.animal==='mascot'?MASCOTS.portrait(p.skin,p.mascotParts):window.BoomArenaSprites?.url(p.animal,p.skin);
  const hero=$('heroEmoji');hero.textContent=portrait?'':animal.emoji;
  hero.className=portrait?'hero-sprite-preview':'';
  hero.style.backgroundImage=portrait?`url("${portrait}")`:'';hero.style.backgroundSize=p.animal==='mascot'?'100% 100%':'400% 400%';
  hero.style.filter=CATALOG.FILTER_SKIN(p.skin);
  $('avatarArt').style.setProperty('--avatar-tone',skin.color);
  const accessoryEmoji={none:'',scarf:'🧣',goggles:'🥽',flower:'🌸',cap:'🧢'}[p.accessory]||'';
  hero.dataset.accessorySymbol=accessoryEmoji;
  $('heroRole').textContent=skin.label+' · Nível '+(cloud?p.level:level());
  if($('trailSummary'))$('trailSummary').textContent='🐾 '+(TRAILS.find(v=>v.id===p.trail)?.label||'Pegadas suaves')+' · 🐉 '+(MOUNTS.find(v=>v.id===p.mount)?.label||'A pé');
  $('profileNickname').textContent=p.name;
  $('profileLevel').textContent=(cloud?p.level:level());
  $('profileGames').textContent=p.played.toLocaleString('pt-BR');
  $('profileWins').textContent=p.wins.toLocaleString('pt-BR');
  if($('shopCoins'))$('shopCoins').textContent=p.coins.toLocaleString('pt-BR');
  if($('shopLevel'))$('shopLevel').textContent='NÍVEL '+(cloud?p.level:level());
  if($('shopNickname')&&document.activeElement!==$('shopNickname'))$('shopNickname').value=p.name==='Visitante'?'':p.name;
  if($('onlineName')&&document.activeElement!==$('onlineName')&&!$('onlineName').disabled)$('onlineName').value=p.name==='Visitante'?'':p.name;
  if($('shopNickname'))$('shopNickname').disabled=Boolean(cloud);
  if($('shopSaveName'))$('shopSaveName').disabled=Boolean(cloud);
  if($('shopNoteCloud')){
   $('shopNoteCloud').hidden=false;
   $('shopNoteCloud').textContent=cloud?'CONTA ONLINE: moedas, skins e montarias sincronizadas neste servidor. As partidas solo usam outra carteira.':'MODO VISITANTE: moedas e conquistas são salvas somente neste navegador. Ao entrar numa conta, a carteira online será separada.';
  }
  if($('shopPreview')){
   const portraitEl=$('shopPreview');portraitEl.textContent='';
   portraitEl.className='shop-sprite-preview shop-static-fallback';portraitEl.style.backgroundImage=`url("${portrait}")`;portraitEl.style.backgroundSize=p.animal==='mascot'?'100% 100%':'400% 400%';portraitEl.dataset.accessorySymbol=accessoryEmoji;
   portraitEl.style.filter=CATALOG.FILTER_SKIN(p.skin);
   $('shopPreview').style.setProperty('--skin-glow',skin.color);
   $('shopPreviewName').textContent=`${animal.label} · ${skin.label}`;
  }
 }
 function updateTryOn(){
  const box=$('shopTryOn');if(!box)return;
  box.hidden=!tryOn;
  if(!tryOn)return;
  const p=active(),item=tryOn.item,owned=tryOn.owned;
  $('shopTryName').textContent=item.label;
  const shortfall=Math.max(0,item.cost-p.coins);
  $('shopTryInfo').textContent=!owned&&item.packOnly?'Disponível exclusivamente na aba ☢ PACOTES CAOS.':owned?'Este item é seu. A prévia não alterou o equipamento.':
   shortfall?`Preço: ${item.cost.toLocaleString('pt-BR')} moedas · faltam ${shortfall.toLocaleString('pt-BR')} moedas.`:
   `Preço: ${item.cost.toLocaleString('pt-BR')} moedas · confirme antes de gastar.`;
  $('shopTryConfirm').disabled=!!shortfall||!!(item.packOnly&&!owned);
  $('shopTryConfirm').textContent=owned?'✓ EQUIPAR':`🪙 COMPRAR POR ${item.cost.toLocaleString('pt-BR')}`;
  // Keep the preview label synchronized without touching the actual equipped selection.
  const preview=getPreviewSelection();
  const chosenAnimal=ANIMALS.find(v=>v.id===preview.animal)||ANIMALS[0];
  const chosenSkin=SKINS.find(v=>v.id===preview.skin)||SKINS[0];
  const art=chosenAnimal.id==='mascot'?MASCOTS.portrait(preview.skin,preview.mascotParts):window.BoomArenaSprites?.url(preview.animal,preview.skin);
  const previewArt=$('shopPreview');if(previewArt){previewArt.style.backgroundImage=art?`url("${art}")`:'';previewArt.style.filter=CATALOG.FILTER_SKIN(preview.skin);previewArt.style.setProperty('--skin-glow',chosenSkin.color);}
  $('shopPreviewName').textContent=`Provando: ${chosenAnimal.label} · ${chosenSkin.label}`;
 }
 function cancelTryOn(){tryOn=null;refresh();}
 function selectTryOn(tabName,item,owned){
  const field={animals:'animal',skins:'skin',accessories:'accessory',trails:'trail',mounts:'mount',chaos:'pack'}[tabName];
  if(!field)return;
  tryOn={field,tab:tabName,item,owned};
  status(`Prévia de ${item.label}. Nenhuma moeda foi gasta.`);
  updateTryOn();renderGrid();
 }
 function confirmTryOn(){
  if(!tryOn)return;
  const {item,field,owned}=tryOn,p=active();
  if(item.packOnly&&!owned){status('Este item vem apenas no pacote Caos correspondente.');return;}
  if(!owned&&p.coins<item.cost){status('Moedas insuficientes.');updateTryOn();return;}
  if(field==='pack'){
    if(cloud){window.BoomArenaNetwork?.sendProfileAction({type:'shop_buy_pack',pack:item.id});tryOn=null;refresh();status('Compra do pacote enviada para confirmação do servidor.');return;}
    if(!owned){p.coins-=item.cost;p.unlockedPacks.push(item.id);for(const [setName,id] of [['unlocked',item.skin],['unlockedAccessories',item.accessory],['unlockedMounts',item.mount],['unlockedTrails',item.trail]])if(!p[setName].includes(id))p[setName].push(id);}
    Object.assign(p,{skin:item.skin,accessory:item.accessory,mount:item.mount,trail:item.trail});tryOn=null;save();notify();status('☢ Pacote '+item.label+' equipado!');return;
  }
  if(cloud){
   const actions={animal:{type:'profile_animal',animal:item.id},skin:{type:owned?'profile_skin':'shop_buy',skin:item.id},accessory:{type:owned?'profile_accessory':'shop_buy_accessory',accessory:item.id},trail:{type:'profile_trail',trail:item.id},mount:{type:owned?'profile_mount':'shop_buy_mount',mount:item.id}};
   window.BoomArenaNetwork?.sendProfileAction(actions[field]);
   tryOn=null;refresh();status('Pedido enviado ao servidor. Aguarde a confirmação da conta.');return;
  }
  if(!owned){
   p.coins-=item.cost;
   if(field==='skin')p.unlocked.push(item.id);
   if(field==='accessory')p.unlockedAccessories.push(item.id);
   if(field==='mount')p.unlockedMounts.push(item.id);
   if(field==='trail'&&!p.unlockedTrails.includes(item.id))p.unlockedTrails.push(item.id);
  }
  p[field]=item.id;tryOn=null;save();renderGrid();notify();
  status((owned?'Equipado: ':'Comprado e equipado: ')+item.label+'!');
 }
 function renderMilestones(){
  const holder=$('missionList');if(!holder||!PROGRESS)return;
  holder.replaceChildren();
  const p=active(),goals=PROGRESS.milestones({played:p.played,wins:p.wins,kills:p.kills});
  const complete=goals.filter(v=>v.complete).length;
  $('missionCount').textContent=`${complete}/${goals.length}`;
  for(const goal of goals){
   const row=document.createElement('div');row.className='mission-line'+(goal.complete?' mission-done':'');
   const symbol=document.createElement('span');symbol.textContent=goal.icon;
   const info=document.createElement('div');const strong=document.createElement('strong');strong.textContent=goal.label;
   const desc=document.createElement('small');desc.textContent=goal.complete?'✓ Concluído':`${goal.progress}/${goal.target} · ${goal.hint}`;
   const track=document.createElement('span');track.className='mission-track';const fill=document.createElement('span');fill.style.width=`${goal.progress/goal.target*100}%`;track.append(fill);
   info.append(strong,desc,track);row.append(symbol,info);holder.append(row);
  }
  if($('missionNote'))$('missionNote').textContent=cloud?'Conquistas de partida na conta; esta coleção resume jogos e vitórias.':'Conquistas locais, sem impacto nos poderes ou na economia.';
 }
 function renderGrid(){
  const p=active();
  const grid=$('shopChoices');if(!grid)return;grid.replaceChildren();if(tab==='builder'){grid.hidden=true;return;}grid.hidden=false;
  const entries=tab==='chaos'?PACKS:tab==='animals'?ANIMALS:tab==='skins'?SKINS:tab==='trails'?TRAILS:tab==='mounts'?MOUNTS:ACCESSORIES;
  for(const entry of entries){
   const isPack=tab==='chaos',isAnimal=tab==='animals',isAccessory=tab==='accessories',isTrail=tab==='trails',isMount=tab==='mounts',active=isPack?(p.skin===entry.skin&&p.mount===entry.mount&&p.accessory===entry.accessory&&p.trail===entry.trail):isAnimal?p.animal===entry.id:isAccessory?p.accessory===entry.id:isTrail?p.trail===entry.id:isMount?p.mount===entry.id:p.skin===entry.id;
   const owned=isPack?(p.unlockedPacks||[]).includes(entry.id):isAnimal||(isTrail?(!entry.packOnly||(p.unlockedTrails||[]).includes(entry.id)):isAccessory?entry.cost===0&&!entry.packOnly||(p.unlockedAccessories||[]).includes(entry.id):isMount?entry.cost===0&&!entry.packOnly||(p.unlockedMounts||[]).includes(entry.id):p.unlocked.includes(entry.id));
   const btn=document.createElement('button');btn.type='button';btn.className='shop-option'+(active?' selected':'');
   btn.dataset.id=entry.id;btn.dataset.kind=tab;
   const art=document.createElement('span');art.className='shop-option-art';
   if(isAnimal){
     const pic=document.createElement('span');pic.className='shop-sprite-preview';
     pic.style.backgroundImage=`url("${entry.id==='mascot'?MASCOTS.portrait(p.skin,p.mascotParts):window.BoomArenaSprites.url(entry.id,p.skin)}")`;
     if(entry.id==='mascot')pic.style.backgroundSize='100% 100%';art.appendChild(pic);
   }
   else if(isPack||isAccessory||isTrail||isMount){art.textContent=entry.emoji;art.style.background=isMount?'#65506d':isTrail?'#36505e':'#33526b';}
   else {art.textContent='✦';art.style.background=`radial-gradient(circle at 32% 24%, #fff8, transparent 55%),${entry.color}`;art.style.color='#18233d';}
   const title=document.createElement('strong');title.textContent=entry.label;
   const hint=document.createElement('small');hint.textContent=active?'✓ EQUIPADO':owned?'EQUIPAR':entry.packOnly?'☢ NO PACOTE':`🪙 ${entry.cost}`;
   const sub=document.createElement('span');sub.textContent=entry.detail;
   btn.append(art,title,sub,hint);
   btn.setAttribute('aria-label',`${entry.label}, ${active?'equipado':owned?'disponível':`custa ${entry.cost} moedas`}. Ver prévia`);
   btn.classList.toggle('previewing',!!tryOn&&tryOn.tab===tab&&tryOn.item.id===entry.id);
   btn.addEventListener('click',()=>selectTryOn(tab,entry,owned));
   grid.append(btn);
  }
 }
 function renderMascotBuilder(){
  const box=$('mascotBuilder');if(!box)return;box.hidden=tab!=='builder';
  if(box.hidden)return;box.replaceChildren();
  const intro=document.createElement('p');intro.textContent='Monte seu mascote arcade original. Selecione Mascote Arcade na aba Animais para usar sua criação.';box.append(intro);
  const p=active();
  for(const [part,options] of Object.entries(MASCOTS.OPTIONS)){
    const label=document.createElement('strong');label.textContent={helmet:'CAPACETE',eyes:'OLHOS E VISOR',gloves:'LUVAS'}[part];box.append(label);
    const row=document.createElement('div');row.className='mascot-builder-options';
    for(const id of options){
      const button=document.createElement('button');button.type='button';button.className='shop-option'+((p.mascotParts||{})[part]===id?' selected':'');button.textContent=MASCOTS.LABELS[part][id];
      button.addEventListener('click',()=>{
        const parts=MASCOTS.normalize({...p.mascotParts,[part]:id});
        if(cloud){window.BoomArenaNetwork?.sendProfileAction({type:'profile_mascot_parts',mascotParts:parts});status('Montagem sincronizada na conta...');}
        else {state.mascotParts=parts;save();notify();status('Peça equipada!');}
        renderMascotBuilder();
      });row.append(button);
    }box.append(row);
  }
 }
 function refresh(){syncDisplay();renderMilestones();if($('shopModal')&&!$('shopModal').hidden){renderGrid();renderMascotBuilder();updateTryOn();}}
 function open(){tryOn=null;lastFocus=document.activeElement;shopPaused=Boolean(window.BoomArenaGame?.pauseForShop?.());const modal=$('shopModal');modal.hidden=false;modal.setAttribute('aria-hidden','false');status('Experimente antes de confirmar. Skins não aumentam poderes; montarias permitem uma corrida especial apenas na campanha solo.');renderGrid();renderMascotBuilder();syncDisplay();updateTryOn();$('shopClose').focus();}
 function close(){tryOn=null;const modal=$('shopModal');modal.hidden=true;modal.setAttribute('aria-hidden','true');if(shopPaused){window.BoomArenaGame?.resumeFromShop?.();shopPaused=false;}lastFocus?.focus?.();}
 function earnSolo({won=false,kills=0}={}){
  const coins=20+(won?60:0)+Math.min(8,clamp(kills,100))*10;
  state.coins+=coins;state.earned+=coins;state.played++;state.kills+=clamp(kills,100);if(won)state.wins++;
  state.xp+=35+(won?95:0)+Math.min(8,clamp(kills,100))*15;
  save();return coins;
 }
 // Moedas da campanha são locais, mesmo que exista uma conta online conectada.
 // A moeda é debitada ANTES de reiniciar a fase; nunca no navegador multiplayer.
 function localCoins(){return state.coins;}
 function spendStoryCoins(cost){
  if(!Number.isInteger(cost)||cost<=0||state.coins<cost)return false;
  state.coins-=cost;save();return true;
 }
 function earnOnline({matchId,coins,won=false}={}){
  if(cloud)return 0;
  if(typeof matchId!=='string'||matchId.length<8||matchId.length>64||state.claimed.includes(matchId))return 0;
  const amount=clamp(coins,250);state.claimed.push(matchId);state.claimed=state.claimed.slice(-100);
  state.coins+=amount;state.earned+=amount;state.played++;if(won)state.wins++;
  state.xp+=35+(won?95:0);save();return amount;
 }
 function setNickname(input){if(cloud)return cloud.name;state.name=normalizeName(input);save();return state.name;}
 $('openShopBtn').addEventListener('click',open);
 $('headerShopBtn').addEventListener('click',open);
 $('shopClose').addEventListener('click',close);
 $('shopBottomClose').addEventListener('click',close);
 $('shopBackdrop').addEventListener('click',close);
 $('shopTryCancel').addEventListener('click',cancelTryOn);
 $('shopTryConfirm').addEventListener('click',confirmTryOn);
 $('shopModal').addEventListener('keydown',e=>{if(e.key==='Escape'){e.stopPropagation();close();}});
 $('shopSaveName').addEventListener('click',()=>{if(cloud){status('O nome da conta é fixo nesta versão.');return;}setNickname($('shopNickname').value);status('Apelido salvo neste navegador!');});
 $('shopNickname').addEventListener('keydown',e=>{if(e.key==='Enter'){$('shopSaveName').click();}});
 for(const btn of document.querySelectorAll('[data-shop-tab]'))btn.addEventListener('click',()=>{
  tryOn=null;tab=btn.dataset.shopTab;document.querySelectorAll('[data-shop-tab]').forEach(b=>{const selected=b===btn;b.classList.toggle('selected',selected);b.setAttribute('aria-pressed',String(selected));});
  status(tab==='chaos'?'Pacotes Caos: skin, montaria, acessório e rastro em uma compra com moedas do jogo.':tab==='animals'?'Escolha seu bichinho ou Mascote Arcade.':tab==='accessories'?'Colecione acessórios de vários preços.':tab==='trails'?'Escolha suas pegadas.':tab==='mounts'?'Montarias: visuais online e corrida de 2 casas a cada 10s na campanha solo.':tab==='builder'?'Monte seu mascote escolhendo cada peça.':'Desbloqueie skins com moedas ganhas nas partidas.');renderGrid();renderMascotBuilder();updateTryOn();
 });
 window.BoomArenaCosmetics={ANIMALS,SKINS,ACCESSORIES,TRAILS,MOUNTS,PACKS,getSelection,getPreviewSelection,getProfile,earnSolo,earnOnline,localCoins,spendStoryCoins,setNickname,setCloudProfile,open,refresh};
 refresh();
})();

;

/* --- arena-rules.js --- */
/* VYRON — shared deterministic-sized rules for browser and multiplayer. */
(function(root,factory){
  const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaRules=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const COLS=25,ROWS=17;
  const ARENA_SIZES=Object.freeze({small:Object.freeze({cols:19,rows:13,label:'Compacta'}),medium:Object.freeze({cols:25,rows:17,label:'Clássica'}),large:Object.freeze({cols:35,rows:25,label:'Gigante'}),chaos:Object.freeze({cols:45,rows:31,label:'Caos total'}),
    // TikTok (VYRON Estúdio): mapas gigantes deitados e em pé (9:16) para dezenas de jogadores do chat.
    giant:Object.freeze({cols:63,rows:35,label:'Gigante TikTok'}),giantv:Object.freeze({cols:35,rows:63,label:'Gigante TikTok em pé'}),
    mega:Object.freeze({cols:81,rows:45,label:'Mega TikTok'}),megav:Object.freeze({cols:45,rows:81,label:'Mega TikTok em pé'}),
    // v7.53: compacto (a metade do gigante): PC/celular fraco e rodadas rápidas com menos gente.
    compact:Object.freeze({cols:45,rows:25,label:'Compacto TikTok'}),compactv:Object.freeze({cols:25,rows:45,label:'Compacto TikTok em pé'})});
  const TIKTOK_SIZES=Object.freeze(['giant','giantv','mega','megav','compact','compactv']);
  const LAYOUTS=Object.freeze({classic:'Equilibrado',lanes:'Corredores',maze:'Labirinto',cross:'Encruzilhadas',chaos:'Caos total'});
  function normalizeSize(size){return Object.hasOwn(ARENA_SIZES,size)?size:'medium';}
  function normalizeLayout(layout){return Object.hasOwn(LAYOUTS,layout)?layout:'classic';}
  function spawnsFor(size='medium'){
    const {cols:c,rows:r}=ARENA_SIZES[normalizeSize(size)];const mx=Math.floor(c/2),my=Math.floor(r/2);
    const starts=[[1,1],[c-2,r-2],[c-2,1],[1,r-2],[mx,1],[mx,r-2],[1,my],[c-2,my]];
    if(normalizeSize(size)==='chaos'||TIKTOK_SIZES.includes(normalizeSize(size)))starts.push([Math.floor(c/4)|1,3],[c-2-(Math.floor(c/4)|1),r-4],[c-4,Math.floor(r/4)|1],[3,r-2-(Math.floor(r/4)|1)]);
    // (TikTok: os do chat nascem em qualquer lugar livre do mapa — game.js escolhe e abre as caixas em volta)
    return starts;
  }
  const SPAWNS=spawnsFor('medium');
  const POWER_TYPES=['fire','fire','bomb','speed','slide','shield','dash','remote','freeze','spark','flare','titan','skull','skullgreen','skullred','skullorange','skullblue'];
  const CURSE_TYPES=['skull','skullgreen','skullred','skullorange','skullblue'];
  const MAPS=Object.freeze(['forest','desert','frost','volcano','ruins','neon','amazonia','caatinga','cerrado','pantanal','mataatlantica','pampas','chaos']);
  const MAP_NAMES=Object.freeze({forest:'Floresta',desert:'Deserto',frost:'Gelo',volcano:'Vulcão',ruins:'Ruínas',neon:'Neon',amazonia:'Amazônia · Norte',caatinga:'Caatinga · Nordeste',cerrado:'Cerrado · Centro-Oeste',pantanal:'Pantanal · Centro-Oeste',mataatlantica:'Mata Atlântica · Sudeste',pampas:'Pampas · Sul',chaos:'Caos Total'});
  const MAP_PATTERNS=Object.freeze({
    forest:{crate:.78,passage:.43,armor:.155,crystal:.075},desert:{crate:.76,passage:.32,armor:.12,crystal:.055},
    frost:{crate:.79,passage:.40,armor:.14,crystal:.07},volcano:{crate:.80,passage:.38,armor:.21,crystal:.095},
    ruins:{crate:.81,passage:.33,armor:.24,crystal:.10},neon:{crate:.77,passage:.24,armor:.12,crystal:.055},
    amazonia:{crate:.73,passage:.53,armor:.12,crystal:.055},caatinga:{crate:.71,passage:.41,armor:.18,crystal:.06},
    cerrado:{crate:.75,passage:.48,armor:.14,crystal:.055},pantanal:{crate:.69,passage:.53,armor:.10,crystal:.08},
    mataatlantica:{crate:.79,passage:.46,armor:.17,crystal:.07},pampas:{crate:.67,passage:.58,armor:.095,crystal:.04},chaos:{crate:.72,passage:.60,armor:.20,crystal:.11}
  });
  function corridor(map,x,y,layout,c,r){
    if(layout==='lanes')return y%4===1||x%8===3;
    if(layout==='maze')return y%4===1&&x%7!==0||x%6===3&&y%5!==0;
    if(layout==='cross')return Math.abs(x-Math.floor(c/2))<=1||Math.abs(y-Math.floor(r/2))<=1||x%9===3||y%7===2;
    if(layout==='chaos')return Math.abs(x-Math.floor(c/2))<=1||Math.abs(y-Math.floor(r/2))<=1||x%5===1||y%5===1||(x+y)%9===0;
    if(map==='desert')return x%6===3||y%8===4;
    if(map==='frost')return y%5===1||x%8===3;
    if(map==='volcano')return (x+y)%7===2||x%9===5;
    if(map==='ruins')return x%5===2||y%6===3;
    if(map==='neon')return x%6===1||y%5===2;
    if(map==='amazonia')return x%6===3||y%5===2||(x+y)%9===2;
    if(map==='caatinga')return x%7===3||y%8===3;
    if(map==='cerrado')return x%8===3||y%6===3;
    if(map==='pantanal')return x%6===1||y%6===3;
    if(map==='mataatlantica')return x%7===2||y%6===1;
    if(map==='pampas')return x%9===4||y%7===4;
    if(map==='chaos')return x%5===1||y%5===1||(x+y)%7===0||Math.abs(x-Math.floor(c/2))<=1||Math.abs(y-Math.floor(r/2))<=1;
    return x%7===3||y%7===4;
  }
  const MODES=['ffa','team2','team4'];
  const teamOf=(slot,mode)=>mode==='ffa'?null:slot%2;
  const requiredPlayers=mode=>mode==='team2'?4:mode==='team4'?8:2;
  const k=(x,y)=>x+','+y;
  const inBounds=(x,y,c,r)=>x>=0&&x<c&&y>=0&&y<r;
  const isWall=(x,y,c,r)=>x===0||y===0||x===c-1||y===r-1||(x%2===0&&y%2===0&&((x/2+y/2)%3===0));
  function validateCustom(input,size){
    const key=normalizeSize(size),{cols,rows}=ARENA_SIZES[key];
    if(!Array.isArray(input)||input.length!==rows)return {ok:false,error:'Número de linhas inválido'};
    if(!input.every(row=>Array.isArray(row)&&row.length===cols&&row.every(v=>Number.isInteger(v)&&v>=0&&v<=4)))
      return {ok:false,error:'Quadrados inválidos; use somente 0, 1, 2, 3 ou 4'};
    for(let y=0;y<rows;y++)for(let x=0;x<cols;x++)if(x===0||y===0||x===cols-1||y===rows-1){if(input[y][x]!==1)return {ok:false,error:'A borda deve ser uma parede'};}
    const starts=spawnsFor(key);
    for(const [sx,sy] of starts){
      if(input[sy][sx]!==0)return {ok:false,error:'Um ponto de início está bloqueado'};
      if([[1,0],[-1,0],[0,1],[0,-1]].filter(([dx,dy])=>input[sy+dy]?.[sx+dx]===0).length<2)
        return {ok:false,error:'Cada início precisa de duas saídas livres'};
    }
    // Cells with breakable crates count as connected after clearing them; stone/crystal do not.
    const queue=[starts[0]],visited=new Set([k(...starts[0])]);
    for(let i=0;i<queue.length;i++)for(const [dx,dy] of [[1,0],[-1,0],[0,1],[0,-1]]){
      const x=queue[i][0]+dx,y=queue[i][1]+dy,id=k(x,y);
      if(inBounds(x,y,cols,rows)&&input[y][x]!==1&&input[y][x]!==4&&!visited.has(id)){visited.add(id);queue.push([x,y]);}
    }
    if(starts.some(([x,y])=>!visited.has(k(x,y))))return {ok:false,error:'Os oito pontos de início devem se conectar após quebrar caixas'};
    return {ok:true,size:key,tiles:input.map(row=>row.slice())};
  }
  // V4.2: rotas conectadas de combate. Cada jogador tem acesso a pelo
  // menos dois caminhos para chegar ao centro sem destruir caixas.
  // As rotas largas nas laterais permitem contornar ataques frontais;
  // caixas fora das rotas criam cobertura, emboscadas e disputa por recursos.
  function carveCombatRoutes(tiles,starts,layout){
    const rows=tiles.length,cols=tiles[0].length;
    const midOdd=(length)=>Math.max(3,Math.min(length-4,Math.floor(length/2)|1));
    const cx=midOdd(cols),cy=midOdd(rows);
    const lx=3,rx=cols-4,ty=3,by=rows-4;
    const open=(x,y)=>{if(x>0&&y>0&&x<cols-1&&y<rows-1&&tiles[y][x]!==1)tiles[y][x]=0;};
    const horizontal=(y,x0,x1)=>{for(let x=x0;x<=x1;x++)open(x,y);};
    const vertical=(x,y0,y1)=>{for(let y=y0;y<=y1;y++)open(x,y);};
    // Duas rotas de flanqueamento + corredor central de confronto.
    horizontal(ty,1,cols-2);horizontal(by,1,cols-2);
    horizontal(cy,1,cols-2);
    vertical(lx,1,rows-2);vertical(rx,1,rows-2);vertical(cx,1,rows-2);
    // Ligação dos spawns centrais; pontos de saída já eram desbloqueados.
    for(const [sx,sy] of starts){
      if(sy===1||sy===rows-2){horizontal(sy,Math.max(1,sx-2),Math.min(cols-2,sx+2));}
      if(sx===1||sx===cols-2){vertical(sx,Math.max(1,sy-2),Math.min(rows-2,sy+2));}
    }
    // Nos mapas de corredores, duas rotas extras tornam flanqueios possíveis;
    // no labirinto, o centro recebe um anel de circulação menor.
    if(layout==='lanes'){
      const x=Math.max(3,cx-4),x2=Math.min(cols-4,cx+4);
      vertical(x,ty,by);vertical(x2,ty,by);
    }else if(layout==='maze'){
      horizontal(Math.max(1,cy-2),lx,rx);horizontal(Math.min(rows-2,cy+2),lx,rx);
    }else if(layout==='cross'){
      vertical(Math.max(3,cx-2),ty,by);vertical(Math.min(cols-4,cx+2),ty,by);
    }else if(layout==='chaos'){
      horizontal(Math.max(1,cy-3),1,cols-2);horizontal(Math.min(rows-2,cy+3),1,cols-2);
      vertical(Math.max(3,cx-4),1,rows-2);vertical(Math.min(cols-4,cx+4),1,rows-2);
      for(let step=5;step<Math.min(cols,rows)-5;step+=6){open(step,cy);open(cx,step);}
    }
  }
  function makeArena(random=Math.random,{dynamic=false,map='forest',size='medium',layout='classic',customTiles=null}={}){
    if(!MAPS.includes(map))map='forest';size=normalizeSize(size);layout=normalizeLayout(layout);
    const {cols,rows}=ARENA_SIZES[size],starts=spawnsFor(size),config=MAP_PATTERNS[map];
    const approved=customTiles?validateCustom(customTiles,size):null;
    const tiles=approved?.ok?approved.tiles:Array.from({length:rows},(_,y)=>Array.from({length:cols},(_,x)=>{
      if(isWall(x,y,cols,rows))return 1;
      const passage=corridor(map,x,y,layout,cols,rows);
      // Different corridor structures remain traversable even before bonuses.
      const chance=passage?(layout==='maze'?.21:layout==='cross'?.10:layout==='chaos'?.06:config.passage):config.crate;
      return random()<chance?2:0;
    }));
    const safe=new Set();
    for(const [sx,sy] of starts){for(const [dx,dy] of [[0,0],[1,0],[-1,0],[0,1],[0,-1]]){
      const x=sx+dx,y=sy+dy;if(inBounds(x,y,cols,rows)&&tiles[y][x]!==1){safe.add(k(x,y));if(!approved?.ok)tiles[y][x]=0;}
    }}
    if(!approved?.ok){
      for(const [sx,sy] of starts)for(let dy=-3;dy<=3;dy++)for(let dx=-3;dx<=3;dx++){
        const d=Math.abs(dx)+Math.abs(dy),x=sx+dx,y=sy+dy;
        if(d<2||d>3||!inBounds(x,y,cols,rows)||tiles[y][x]===1||safe.has(k(x,y)))continue;
        if(random()<.86)tiles[y][x]=2;
      }
      if(dynamic)for(let y=1;y<rows-1;y++)for(let x=1;x<cols-1;x++){
        if(tiles[y][x]!==2||safe.has(k(x,y)))continue;
        if(starts.some(([sx,sy])=>Math.abs(x-sx)+Math.abs(y-sy)<4))continue;
        const roll=random();if(roll<config.crystal*.34)tiles[y][x]=4;
        else if(roll<config.crystal*.34+config.armor)tiles[y][x]=3;
      }
    }
    if(!approved?.ok)carveCombatRoutes(tiles,starts,layout);
    // Os sorteios de cristais são raros; não permita uma arena de equipe
    // sem nenhum cristal ou caixa blindada. Reaproveite caixas existentes
    // fora dos spawns e das rotas livres, sem bloquear caminho novo.
    if(dynamic&&!approved?.ok){
      const candidates=[];
      for(let y=2;y<rows-2;y++)for(let x=2;x<cols-2;x++){
        if(tiles[y][x]!==2||starts.some(([sx,sy])=>Math.abs(x-sx)+Math.abs(y-sy)<5))continue;
        candidates.push([x,y]);
      }
      for(const special of [4,3])if(!tiles.some(row=>row.includes(special))&&candidates.length){
        const [x,y]=candidates.shift();tiles[y][x]=special;
      }
    }
    const hiddenItems=new Map();
    for(let y=1;y<rows-1;y++)for(let x=1;x<cols-1;x++)if((tiles[y][x]===2||tiles[y][x]===3)&&random()<(size==='chaos'?.67:.59)){
      const roll=random();
      hiddenItems.set(k(x,y),roll<.10?CURSE_TYPES[Math.floor(random()*CURSE_TYPES.length)]:POWER_TYPES[Math.floor(random()*POWER_TYPES.length)]);
    }
    const portalCandidates=[];
    for(let y=2;y<rows-2;y++)for(let x=2;x<cols-2;x++){
      if(tiles[y][x]!==0||starts.some(([sx,sy])=>Math.abs(x-sx)+Math.abs(y-sy)<5))continue;
      portalCandidates.push({x,y});
    }
    const portalLimit=size==='chaos'||TIKTOK_SIZES.includes(size)?6:4;
    const chosen=[];while(portalCandidates.length&&chosen.length<portalLimit){
      const idx=Math.floor(random()*portalCandidates.length);
      const point=portalCandidates.splice(Math.min(idx,portalCandidates.length-1),1)[0];
      if(chosen.every(p=>Math.abs(p.x-point.x)+Math.abs(p.y-point.y)>=(size==='small'?5:size==='chaos'?9:7)))chosen.push(point);
    }
    const portals=[];
    if(chosen.length>=2){
      const pairs=chosen.length>=6?[[chosen[0],chosen[5]],[chosen[1],chosen[4]],[chosen[2],chosen[3]]]:chosen.length>=4?[[chosen[0],chosen[3]],[chosen[1],chosen[2]]]:[[chosen[0],chosen[1]]];
      pairs.forEach(([a,b],channel)=>{portals.push({x:a.x,y:a.y,toX:b.x,toY:b.y,channel});portals.push({x:b.x,y:b.y,toX:a.x,toY:a.y,channel});});
    }
    return {tiles,hiddenItems,portals,cols,rows,spawns:starts,size,layout,custom:!!approved?.ok};
  }
  return {COLS,ROWS,SPAWNS,ARENA_SIZES,TIKTOK_SIZES,LAYOUTS,normalizeSize,normalizeLayout,spawnsFor,validateCustom,POWER_TYPES,MAPS,MAP_NAMES,MAP_PATTERNS,MODES,teamOf,requiredPlayers,makeArena};
});

;

/* --- bomb-styles.js --- */
/* VYRON 4.1 — pavio padrão, Mau Contato e congelamento compartilhados entre cliente e servidor. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaBombStyles=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const FUSE_SECONDS=3.0;
 const MISFIRE_MIN=.65,MISFIRE_MAX=5.0;
 const FREEZE_SECONDS=2.0,FREEZE_RADIUS=3;
 const TYPES=Object.freeze({
  classic:Object.freeze({name:'Clássica',icon:'●',color:'#183651',light:'#a8ebff',rangeBonus:0,fuse:FUSE_SECONDS}),
  spark:Object.freeze({name:'Mau Contato',icon:'✧',color:'#d6a534',light:'#fff6bb',rangeBonus:1,fuse:null}),
  flare:Object.freeze({name:'Solar',icon:'✹',color:'#e66b31',light:'#fff2a3',rangeBonus:2,fuse:FUSE_SECONDS}),
  titan:Object.freeze({name:'Titã',icon:'✦',color:'#8256c6',light:'#f0c6ff',rangeBonus:3,fuse:FUSE_SECONDS})
 });
 const ids=Object.freeze(Object.keys(TYPES));
 function normalize(id){return Object.hasOwn(TYPES,id)?id:'classic';}
 function isBonus(id){return id==='spark'||id==='flare'||id==='titan';}
 function unlock(character,id){if(!isBonus(id))return false;character.bombStyles=Array.isArray(character.bombStyles)?character.bombStyles:['classic'];if(!character.bombStyles.includes(id))character.bombStyles.push(id);character.bombStyle=id;return true;}
 function select(character,id){if(!character||!Object.hasOwn(TYPES,id))return false;const allowed=Array.isArray(character.bombStyles)?character.bombStyles:['classic'];if(!allowed.includes(normalize(id)))return false;character.bombStyle=normalize(id);return true;}
 function next(character){const owned=ids.filter(id=>(character.bombStyles||['classic']).includes(id));const index=owned.indexOf(normalize(character.bombStyle));character.bombStyle=owned[(index+1)%owned.length]||'classic';return character.bombStyle;}
 function secondsLeft(bomb){return Math.max(0,(Number.isFinite(bomb?.fuse)?bomb.fuse:FUSE_SECONDS)-(Number.isFinite(bomb?.age)?bomb.age:0));}
 function progress(bomb){const fuse=Number.isFinite(bomb?.fuse)&&bomb.fuse>0?bomb.fuse:FUSE_SECONDS;return Math.max(0,Math.min(1,1-secondsLeft(bomb)/fuse));}
 function freezeRemaining(bomb,now){return Math.max(0,(Number.isFinite(bomb?.frozenUntil)?bomb.frozenUntil:0)-(Number.isFinite(now)?now:0));}
 /** Aplica o tempo de congelamento apenas aos pavios existentes na área (distância Manhattan). */
 function freezeNear(bombs,x,y,now,radius=FREEZE_RADIUS,duration=FREEZE_SECONDS){
  if(!Array.isArray(bombs)||!Number.isFinite(now))return 0;
  let count=0;
  for(const b of bombs){
   if(Math.abs(b.x-x)+Math.abs(b.y-y)>radius||b.age>=b.fuse)continue;
   b.frozenUntil=Math.max(Number.isFinite(b.frozenUntil)?b.frozenUntil:0,now)+duration;
   count++;
  }
  return count;
 }
 /** Usa o intervalo exato do frame para não perder segundos ao terminar o congelamento. */
 function advance(bomb,delta,now){
  if(!bomb||!Number.isFinite(delta)||delta<=0)return;
  const end=Number.isFinite(now)?now:delta,start=end-delta;
  const frozen=Number.isFinite(bomb.frozenUntil)?Math.max(0,Math.min(end,bomb.frozenUntil)-start):0;
  bomb.age=(Number.isFinite(bomb.age)?bomb.age:0)+Math.max(0,delta-frozen);
 }
 function create(character,owner,id,x,y,random=Math.random){
  const type=normalize(character?.bombStyle),style=TYPES[type];
  const roll=type==='spark'?Number(random()):0;
  const n=Number.isFinite(roll)?Math.min(1,Math.max(0,roll)):0;
  const fuse=type==='spark'?Math.round((MISFIRE_MIN+n*(MISFIRE_MAX-MISFIRE_MIN))*100)/100:FUSE_SECONDS;
  return {id,owner,x,y,style:type,range:Math.min(12,Math.max(1,(character?.range||2)+style.rangeBonus)),age:0,fuse,frozenUntil:0,dx:0,dy:0};
 }
 return {FUSE_SECONDS,MISFIRE_MIN,MISFIRE_MAX,FREEZE_SECONDS,FREEZE_RADIUS,TYPES,ids,normalize,isBonus,unlock,select,next,secondsLeft,progress,freezeRemaining,freezeNear,advance,create};
});

;

/* --- shield-balance.js --- */
/* VYRON 4.1.1 — ajuda de escudo adaptativa, usando somente estatísticas agregadas. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaShieldBalance=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const KEY='vyron-boom-shield-career-v411';
 const number=(v,max=1000000)=>Number.isFinite(Number(v))?Math.max(0,Math.min(max,Number(v))):0;
 function normalize(source){
  const raw=source&&typeof source==='object'?source:{};
  const played=Math.floor(number(raw.played));
  const recent=Array.isArray(raw.recent)?raw.recent.slice(-12).filter(x=>x&&typeof x==='object').map(x=>({won:!!x.won,moves:Math.floor(number(x.moves,3000)),activeSeconds:number(x.activeSeconds,1800)})):[];
  return {played,wins:Math.min(played,Math.floor(number(raw.wins))),moves:number(raw.moves),activeSeconds:number(raw.activeSeconds),recent};
 }
 function fallbackAccount(a){
  if(a?.shieldCareer)return normalize(a.shieldCareer);
  const played=Math.floor(number(a?.played)),wins=Math.min(played,Math.floor(number(a?.wins)));
  const recent=Array.isArray(a?.recent)?a.recent.slice(0,12).reverse().map(r=>({won:!!r?.won,moves:0,activeSeconds:0})):[];
  return normalize({played,wins,recent});
 }
 function record(source,result){
  const c=normalize(source),r={won:!!result?.won,moves:Math.floor(number(result?.moves,3000)),activeSeconds:number(result?.activeSeconds,1800)};
  return normalize({played:c.played+1,wins:c.wins+(r.won?1:0),moves:c.moves+r.moves,activeSeconds:c.activeSeconds+r.activeSeconds,recent:[...c.recent,r]});
 }
 function plan(source){
  const c=normalize(source),recent=c.recent.length?c.recent.slice(-8):[];
  const ratio=(recent.length>=3?recent.filter(r=>r.won).length/recent.length:c.played?c.wins/c.played:0);
  const latestSeconds=recent.reduce((s,r)=>s+r.activeSeconds,0),latestMoves=recent.reduce((s,r)=>s+r.moves,0);
  const totalSeconds=latestSeconds>=40?latestSeconds:c.activeSeconds;
  const totalMoves=latestSeconds>=40?latestMoves:c.moves;
  const pace=totalSeconds>=40?totalMoves/totalSeconds:null;
  const defeats=recent.slice(-3).filter(r=>!r.won).length;
  let tier='learning';
  if(c.played===0)tier='starter';
  else if((c.played>=3&&ratio<.28)||(c.played>=2&&defeats>=2)||(c.played>=2&&pace!==null&&pace<.85)||c.played===1&&c.wins===0)tier='support';
  else if(c.played>=8&&ratio>=.65&&(pace===null||pace>=1.2))tier='expert';
  else if(c.played>=5&&ratio>=.5&&(pace===null||pace>=1.1))tier='advanced';
  const config={
   starter:{label:'Boas-vindas',initial:0,max:2,pickups:4},
   learning:{label:'Em evolução',initial:0,max:2,pickups:4},
   support:{label:'Apoio reforçado',initial:0,max:2,pickups:10},
   advanced:{label:'Experiente',initial:0,max:1,pickups:1},
   expert:{label:'Veterano',initial:0,max:1,pickups:1}
  }[tier];
  return {...config,tier,played:c.played,winRate:ratio,pace};
 }
 function apply(character,config){
  if(!character||!config)return character;
  character.shieldTier=config.tier;character.shieldMax=config.max;character.shieldPickupLimit=config.pickups;
  character.shieldPickups=0;character.shield=Math.min(config.max,Math.floor(number(character.shield,2))); // Preserva só escudo coletado em capítulo anterior; sem proteção inicial gratuita.
  return character;
 }
 function collect(character){
  if(!character)return false;
  const limit=Number.isFinite(character.shieldPickupLimit)?character.shieldPickupLimit:10;
  const max=Number.isFinite(character.shieldMax)?character.shieldMax:2;
  if(character.shield>=max||(character.shieldPickups||0)>=limit)return false;
  character.shield++;character.shieldPickups=(character.shieldPickups||0)+1;return true;
 }
 function load(storage){try{return normalize(JSON.parse(storage.getItem(KEY)||'null'));}catch(_){return normalize(null);}}
 function save(storage,career){try{storage.setItem(KEY,JSON.stringify(normalize(career)));return true;}catch(_){return false;}}
 return {KEY,normalize,fallbackAccount,record,plan,apply,collect,load,save};
});

;

/* --- story-mode.js --- */
/* VYRON Boom Arena 2.3.19 — campanha de 24 fases em seis regiões; progresso local. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStory=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const REGIONS=Object.freeze([
  {id:'beach',name:'Praia das Marés',icon:'🏖️',map:'desert',boss:'Rei Caranguejo Abissal',monster:'crab',subtitle:'A pinça das profundezas',animal:'cat',skin:'sunset',style:'flare',hp:3,range:2,step:.215,attack:4.1,botDifficulty:'easy',story:'A aventura começa nas praias e recifes. Siga a trilha até o monstro do mar.'},
  {id:'mangrove',name:'Manguezal Esquecido',icon:'🌿',map:'forest',boss:'Devorador das Raízes',monster:'thorn',subtitle:'O gigante de espinhos',animal:'hamster',skin:'mint',style:'spark',hp:4,range:3,step:.203,attack:3.8,botDifficulty:'easy',story:'Atravessando as águas, entre nas raízes sinuosas do mangue.'},
  {id:'canyon',name:'Desfiladeiro Sombrio',icon:'🏜️',map:'ruins',boss:'Escorpião das Sombras',monster:'scorpion',subtitle:'O ferrão de cristal',animal:'fox',skin:'galaxy',style:'titan',hp:4,range:3,step:.19,attack:3.6,botDifficulty:'normal',story:'A trilha sobe entre pedras e pontes sobre o cânion.'},
  {id:'desert',name:'Dunas da Miragem',icon:'☀️',map:'desert',boss:'Serpente do Eclipse',monster:'serpent',subtitle:'A ameaça das areias',animal:'rabbit',skin:'gold',style:'flare',hp:5,range:4,step:.18,attack:3.3,botDifficulty:'normal',story:'Depois do desfiladeiro, uma passagem serpenteia pelas dunas.'},
  {id:'mountain',name:'Montanhas Geladas',icon:'🏔️',map:'frost',boss:'Yeti da Nevasca',monster:'yeti',subtitle:'O rugido dos picos',animal:'hamster',skin:'mint',style:'spark',hp:6,range:4,step:.165,attack:3.1,botDifficulty:'hard',story:'Suba por um caminho congelado até o topo das montanhas.'},
  {id:'volcano',name:'Coração do Vulcão',icon:'🌋',map:'volcano',boss:'Golem do Magma',monster:'magma',subtitle:'O colosso do fogo',animal:'fox',skin:'sunset',style:'titan',hp:7,range:5,step:.16,attack:2.9,botDifficulty:'hard',story:'O caminho termina na cratera do vulcão, onde desperta o último chefão.'}
 ]);
 const CHAPTERS=Object.freeze(REGIONS.flatMap((region,r)=>Array.from({length:4},(_,s)=>Object.freeze({
  ...region,region:r,stageInRegion:s+1,level:r*4+s+1,bossActive:s===3,
  bots:s===3?3:s+1,totalEnemies:s===3?4:s+1,
  name:`${region.name} · ${['Trilha Inicial','Passagem Perigosa','Última Travessia','Encontro com o Chefão'][s]}`,
  hp:region.hp,range:region.range+(s===3?0:-1),stageLayout:r*4+s,story:region.story
 }))));
 const KEY='vyron-boom-story-v2318',LEGACY_KEY='vyron-boom-story-v239';
 function clampStage(v){return Math.max(0,Math.min(CHAPTERS.length-1,Number.isFinite(Number(v))?Math.floor(Number(v)):0));}
 function stageFor(region,phase){return Math.max(0,Math.min(5,region))*4+Math.max(0,Math.min(3,phase));}
 function bossFor(stage){return CHAPTERS[clampStage(stage)];}
 function regionFor(stage){return REGIONS[bossFor(stage).region];}
 function readSaved(storage,key){try{return JSON.parse(storage.getItem(key)||'null');}catch(_){return null;}}
 function load(storage){
  const saved=readSaved(storage,KEY);
  if(saved&&typeof saved==='object')return {unlocked:clampStage(saved.unlocked||0),completed:[...new Set(Array.isArray(saved.completed)?saved.completed.filter(n=>Number.isInteger(n)&&n>=0&&n<CHAPTERS.length):[])]};
  const previous=readSaved(storage,LEGACY_KEY);
  if(previous&&typeof previous==='object'){
   const region=Math.min(5,Math.max(0,Number(previous.unlocked)||0));
   const completed=Array.from({length:region*4},(_,i)=>i);
   return {unlocked:region*4,completed};
  }
  return {unlocked:0,completed:[]};
 }
 function win(storage,stage){const progress=load(storage),index=clampStage(stage);if(index>progress.unlocked)return progress;
  if(!progress.completed.includes(index))progress.completed.push(index);
  progress.unlocked=Math.max(progress.unlocked,Math.min(index+1,CHAPTERS.length-1));
  try{storage.setItem(KEY,JSON.stringify(progress));}catch(_){}
  return progress;
 }
 // An online result is a server receipt. Both participants may receive credit even
 // if one had not yet unlocked the host's stage locally (shared campaign).
 function acceptOnlineWin(storage,stage){
  const progress=load(storage),index=clampStage(stage);
  if(!progress.completed.includes(index))progress.completed.push(index);
  progress.unlocked=Math.max(progress.unlocked,Math.min(index+1,CHAPTERS.length-1));
  try{storage.setItem(KEY,JSON.stringify(progress));}catch(_){}
  return progress;
 }
 function syncOnlineProgress(storage,unlocked){
  const value=Math.max(0,Math.min(CHAPTERS.length-1,Number.isFinite(Number(unlocked))?Math.floor(Number(unlocked)):0));
  const progress=load(storage);if(value<=progress.unlocked)return progress;
  progress.unlocked=value;
  for(let n=0;n<value;n++)if(!progress.completed.includes(n))progress.completed.push(n);
  try{storage.setItem(KEY,JSON.stringify(progress));}catch(_){}
  return progress;
 }
 function hit(boss,time){if(!boss?.boss||!boss.alive||time<(boss.invulnerableUntil||0))return {accepted:false,defeated:false};boss.hp=Math.max(0,(boss.hp||1)-1);boss.invulnerableUntil=time+1.1;return {accepted:true,defeated:boss.hp===0};}
 const CURSES=Object.freeze({
  skull:Object.freeze({id:'skull',name:'Lerdeza',icon:'☠',color:'#d88cff',duration:7}),
  skullgreen:Object.freeze({id:'skullgreen',name:'Trava-bomba',icon:'☣',color:'#8fe676',duration:8}),
  skullred:Object.freeze({id:'skullred',name:'Confusão',icon:'🜏',color:'#ff7777',duration:6.5}),
  skullorange:Object.freeze({id:'skullorange',name:'Chama curta',icon:'✹',color:'#ffbd6b',duration:7}),
  skullblue:Object.freeze({id:'skullblue',name:'Bomba em recarga',icon:'◈',color:'#7fdaff',duration:8})
 });
 const CURSE_IDS=Object.freeze(Object.keys(CURSES));
 function normalizeCurse(type){return Object.hasOwn(CURSES,type)?type:'skull';}
 function randomCurse(random=Math.random){return CURSE_IDS[Math.floor((Number(random())||0)*CURSE_IDS.length)%CURSE_IDS.length];}
 function applySkull(character,time,type='skull',duration=null){
  if(!character)return 0;
  const curse=CURSES[normalizeCurse(type)],until=(Number.isFinite(duration)?duration:curse.duration)+time;
  if(curse.id==='skull')character.slowUntil=Math.max(character.slowUntil||0,until);
  if(curse.id==='skullgreen')character.weakUntil=Math.max(character.weakUntil||0,until);
  if(curse.id==='skullred')character.confuseUntil=Math.max(character.confuseUntil||0,until);
  if(curse.id==='skullorange')character.shortFlameUntil=Math.max(character.shortFlameUntil||0,until);
  if(curse.id==='skullblue')character.bombDelayUntil=Math.max(character.bombDelayUntil||0,until);
  character.lastCurse=curse.id;
  return until;
 }
 function slowdown(character,time){
  let factor=1;
  if(character&&time<(character.slowUntil||0))factor*=1.55;
  if(character&&time<(character.shockUntil||0))factor*=1.38;
  if(character&&time<(character.confuseUntil||0))factor*=1.12;
  return factor;
 }
 function bombLimit(character,time){const base=Math.max(1,Number(character?.limit)||1);return character&&time<(character.weakUntil||0)?1:base;}
 function confused(character,time){return !!(character&&time<(character.confuseUntil||0));}
 function scrambleDirection(dir,character,time){return confused(character,time)?({up:'down',down:'up',left:'right',right:'left'}[dir]||dir):dir;}
 const TIME_FIELD=Object.freeze({skull:'slowUntil',skullgreen:'weakUntil',skullred:'confuseUntil',skullorange:'shortFlameUntil',skullblue:'bombDelayUntil'});
 function activeCurses(character,time){return CURSE_IDS.filter(id=>time<(character?.[TIME_FIELD[id]]||0));}
 function bombRange(character,time){const range=Math.max(1,Number(character?.range)||2);return character&&time<(character.shortFlameUntil||0)?Math.max(1,range-2):range;}
 function bombReady(character,time){return !(character&&time<(character.bombDelayUntil||0)&&time<(character.nextCursedBomb||0));}
 function bombPlanted(character,time){if(character&&time<(character.bombDelayUntil||0))character.nextCursedBomb=time+3.1;}
 function stableMap(){return true;}
 // Gera mapas orgânicos com corredores sinuosos e clareiras. Mantém a trilha
 // conectada para que humanos e bots não fiquem isolados por paredes permanentes.
 function generateArena(stage,base,random=Math.random,players=1){
  const info=bossFor(stage),tiles=base.tiles.map(row=>row.slice()),rows=tiles.length,cols=tiles[0].length;
  const r=info.region,variant=info.stageInRegion,mid=Math.floor(rows/2),amp=2.0+(r%3)*.7+(variant%2)*.4;
  const center=x=>Math.max(4,Math.min(rows-5,Math.round(mid+amp*Math.sin((x-1)/(3.2+(r%3)*.5)+variant*1.15+r*.63)+((variant-2)*.25)*(x/(cols-1)-.5)*4)));
  const spans=[4.1,3.5,3.0,3.8];const width=spans[variant-1];
  const scenery=new Set();
  const path=[]
  for(let x=1;x<cols-1;x++)path.push([x,center(x)]);
  const hubXs=[3,Math.round(cols*.37),Math.round(cols*.63),cols-4];
  for(let y=1;y<rows-1;y++)for(let x=1;x<cols-1;x++){
   const distance=Math.abs(y-center(x));
   const hub=hubXs.some((hx,i)=>Math.pow((x-hx)/3.6,2)+Math.pow((y-center(hx))/(2.5+(r+i)%2),2)<=1);
   const inside=distance<=width+(Math.sin(x*1.43+y*.91+stage*2.1)>.62?.6:0)||hub;
   if(!inside){tiles[y][x]=1;scenery.add(`${x},${y}`);continue;}
   // Uma faixa aberta liga todas as clareiras; caixas quebráveis podem ser contornadas.
   const lane=distance<=.9||hubXs.some(hx=>Math.abs(x-hx)<=1&&Math.abs(y-center(hx))<=2);
   tiles[y][x]=lane?0:random()<(.47+variant*.026)?2:0;
   if(!lane&&tiles[y][x]===2&&random()<.07)tiles[y][x]=3;
  }
  const spawnAt=(x,offset=0)=>{
   x=Math.max(2,Math.min(cols-3,x));let y=Math.max(2,Math.min(rows-3,center(x)+offset));
   if(tiles[y][x]===1)y=center(x);
   for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++)if(tiles[y+dy]?.[x+dx]!==undefined&&tiles[y+dy][x+dx]!==1)tiles[y+dy][x+dx]=0;
   return [x,y];
  };
  // Cada rival nasce em uma clareira diferente; o chefão ocupa a última.
  const starts=[spawnAt(2),spawnAt(cols-4),spawnAt(Math.floor(cols*.56),1),spawnAt(Math.floor(cols*.35),-1),spawnAt(cols-3)];
  if(info.bossActive){
   // O quarto adversário é o chefão e jamais divide a mesma casa com um bot.
   starts[4]=spawnAt(cols-3,0);
   starts[1]=spawnAt(cols-6,0);
  }
  if(players===2){
   // Segundo herói nasce próximo ao primeiro, em outra casa, e os inimigos
   // preservam suas posições originais. A quarta fase passa a ter seis atores.
   let extra=spawnAt(3,2);
   if(starts.some(([x,y])=>x===extra[0]&&y===extra[1]))extra=spawnAt(4,-2);
   starts.splice(1,0,extra);
  }
  const used=new Set(starts.map(([x,y])=>`${x},${y}`));
  const hiddenItems=new Map();
  for(let y=1;y<rows-1;y++)for(let x=1;x<cols-1;x++)if([2,3].includes(tiles[y][x])&&random()<.46)
   hiddenItems.set(`${x},${y}`,random()<.13?randomCurse(random):(['fire','speed','bomb','shield','slide','spark','flare','freeze'][Math.floor(random()*8)]));
  // A caveira aparece visivelmente perto da trilha, sem bloquear o início dos jogadores.
  let skull=null;
  for(let dist=0;dist<7&&!skull;dist++){
   const x=Math.min(cols-5,Math.floor(cols*.45)+dist),y=center(x);
   if(tiles[y][x]===0&&!used.has(`${x},${y}`)&&Math.abs(x-starts[0][0])>5)skull={x,y,type:randomCurse(random)};
  }
  const portalA=spawnAt(5,2),portalB=spawnAt(cols-7,-2);
  const portals=portalA[0]===portalB[0]&&portalA[1]===portalB[1]?[]:[
   {x:portalA[0],y:portalA[1],toX:portalB[0],toY:portalB[1],channel:0},
   {x:portalB[0],y:portalB[1],toX:portalA[0],toY:portalA[1],channel:0}
  ];
  for(const portal of portals)hiddenItems.delete(`${portal.x},${portal.y}`);
  if(skull&&portals.some(p=>p.x===skull.x&&p.y===skull.y))skull=null;
  return {tiles,hiddenItems,portals,starts,skull,region:r,stage,route:path,scenery,stable:true};
 }
 return {REGIONS,CHAPTERS,KEY,CURSES,CURSE_IDS,load,win,acceptOnlineWin,syncOnlineProgress,bossFor,regionFor,hit,clampStage,stageFor,generateArena,applySkull,slowdown,bombLimit,bombRange,bombReady,bombPlanted,confused,scrambleDirection,activeCurses,randomCurse,stableMap};
});

;

/* --- story-coop.js --- */
/* Alpha 2.3.19 — Regras puras para história local cooperativa e duelo entre bots.
 * Os inimigos podem combater uns aos outros; os dois heróis são aliados.
 * Funciona fora do navegador e não concede controle privilegiado a clientes online.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStoryCoop=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const humanCount=count=>count===2?2:1;
 const isHero=(c,count=1)=>Boolean(c)&&Number.isInteger(c.id)&&c.id>=0&&c.id<humanCount(count);
 const friendly=(a,b,count=1)=>humanCount(count)===2&&isHero(a,count)&&isHero(b,count);
 const result=(characters,count=1)=>{
  const heroes=characters.filter(c=>isHero(c,count));
  const enemies=characters.filter(c=>!isHero(c,count));
  const heroesAlive=heroes.filter(c=>c.alive).length,enemiesAlive=enemies.filter(c=>c.alive).length;
  // Derrotados podem assistir até o último bot vencer, sem empate artificial.
  return {heroesAlive,enemiesAlive,finished:enemiesAlive===0||heroesAlive===0&&enemiesAlive<=1,
    won:heroesAlive>0&&enemiesAlive===0};
 };
 function opponentList(bot,characters,count=1){
  // Inimigos priorizam o(s) herói(s) vivo(s) durante a campanha.
  // Após a queda de todos os heróis, podem duelar entre si para concluir a rodada.
  const alive=(characters||[]).filter(c=>c&&c.alive&&c.id!==bot?.id);
  const heroes=alive.filter(c=>isHero(c,count));
  return heroes.length?heroes:alive;
 }
 // Nerf da campanha: os bots continuam perseguindo, mas são mais lentos e erram mais.
 const BALANCE=Object.freeze({
  easy:Object.freeze({step:.36,floor:.31,attack:.23,pursuit:.38,flank:.035,think:1.33}),
  normal:Object.freeze({step:.33,floor:.29,attack:.34,pursuit:.52,flank:.065,think:1.26}),
  hard:Object.freeze({step:.30,floor:.27,attack:.46,pursuit:.65,flank:.09,think:1.20})
 });
 const tune=(difficulty='normal')=>BALANCE[difficulty]||BALANCE.normal;
 const botStep=(difficulty='normal',boss=false)=>boss?Math.max(.30,tune(difficulty).step):tune(difficulty).step;
 const botSpeedFloor=(difficulty='normal')=>tune(difficulty).floor;
 const attackChance=(difficulty='normal')=>tune(difficulty).attack;
 const pursuitChance=(difficulty='normal')=>tune(difficulty).pursuit;
 const flankChance=(difficulty='normal')=>tune(difficulty).flank;
 const thinkMultiplier=(difficulty='normal')=>tune(difficulty).think;
 function botBattleTargets(bot,characters,count=1){
  return (characters||[]).filter(c=>c?.alive&&c!==bot&&c.id!==bot?.id&&!isHero(c,count));
 }
 function botsBattleOnly(characters,count=1){
  return !(characters||[]).some(c=>c?.alive&&isHero(c,count))&&
   (characters||[]).filter(c=>c?.alive&&!isHero(c,count)).length>1;
 }
 // Planeja um movimento de perseguição até uma posição com linha de explosão
 // útil. Não atravessa paredes, caixas, bombas, outros personagens ou fogo.
 // Conhece a posição dos heróis apenas nesta fase PvE; não altera PvP.
 function huntStep(bot,heroes,{tiles,passable,danger=()=>0,range=2,history=[],maxNodes=260,goal='caçar jogador'}={}){
  if(!bot||!Array.isArray(heroes)||!Array.isArray(tiles)||typeof passable!=='function')return null;
  const targets=heroes.filter(h=>h?.alive!==false&&h!==bot&&Number.isInteger(h.x)&&Number.isInteger(h.y));
  if(!targets.length)return null;
  const w=tiles[0]?.length||0,h=tiles.length;if(!w)return null;
  const dist=(a,b)=>Math.abs(a.x-b.x)+Math.abs(a.y-b.y);
  const aligned=(node,hero)=>{
   const d=dist(node,hero);
   if(!d||d>Math.max(1,range)||node.x!==hero.x&&node.y!==hero.y)return false;
   const dx=Math.sign(hero.x-node.x),dy=Math.sign(hero.y-node.y);
   for(let i=1;i<d;i++)if(tiles[node.y+dy*i]?.[node.x+dx*i]!==0)return false;
   return true;
  };
  const score=(node)=>Math.min(...targets.map(hero=>{
   const d=dist(node,hero),threat=Number(danger(node.x,node.y))||0;
   return d*5.4+(aligned(node,hero)?-13:0)+node.depth*.32+threat*.72+
    (history.includes(node.x+','+node.y)?3:0);
  }));
  const queue=[{x:bot.x,y:bot.y,depth:0,first:null}],seen=new Set([bot.x+','+bot.y]);
  const initial=score(queue[0]);let chosen=null,best=initial;
  for(let i=0;i<queue.length&&i<maxNodes;i++){
   const node=queue[i];
   if(node.first){const rank=score(node);if(rank<best-.01){best=rank;chosen=node;}}
   if(node.depth>=Math.min(w+h,35))continue;
   for(const [dx,dy] of [[1,0],[-1,0],[0,1],[0,-1]]){
    const x=node.x+dx,y=node.y+dy,k=x+','+y;
    if(x<1||y<1||x>=w-1||y>=h-1||seen.has(k)||!passable(x,y)||danger(x,y)>=10||targets.some(hero=>hero.x===x&&hero.y===y))continue;
    seen.add(k);queue.push({x,y,depth:node.depth+1,first:node.first||[dx,dy]});
   }
  }
  return chosen?{dir:chosen.first,target:targets.reduce((a,b)=>dist(chosen,a)<=dist(chosen,b)?a:b),goal,distance:Math.min(...targets.map(t=>dist(chosen,t)))}:null;
 }
 // Busca curta somente por casas VISÍVEIS e seguras. Com múltiplos rivais,
 // o bot pode iniciar duelos com outros bots em vez de mirar só no humano.
 function duelStep(bot,rivals,{passable,danger=()=>0}={}){
  if(!bot||!Array.isArray(rivals)||typeof passable!=='function')return null;
  const candidates=rivals.filter(c=>c&&c.alive&&c.id!==bot.id&&Math.abs(c.x-bot.x)+Math.abs(c.y-bot.y)<=7);
  if(!candidates.length)return null;
  const closest=candidates.reduce((a,b)=>Math.abs(a.x-bot.x)+Math.abs(a.y-bot.y)<=Math.abs(b.x-bot.x)+Math.abs(b.y-bot.y)?a:b);
  const initial=Math.abs(closest.x-bot.x)+Math.abs(closest.y-bot.y);
  if(initial<=1)return null;
  const directions=[[1,0],[-1,0],[0,1],[0,-1]],queue=[{x:bot.x,y:bot.y,depth:0,first:null}],seen=new Set([`${bot.x},${bot.y}`]);
  let best=null,score=initial*5;
  for(let index=0;index<queue.length&&index<90;index++){
   const cur=queue[index],dist=Math.abs(closest.x-cur.x)+Math.abs(closest.y-cur.y);
   const value=dist*5+cur.depth*.55+(danger(cur.x,cur.y)>1?30:0);
   if(cur.first&&value<score){score=value;best=cur.first;}
   if(cur.depth>=7)continue;
   for(const [dx,dy] of directions){
    const x=cur.x+dx,y=cur.y+dy,k=`${x},${y}`;
    if(seen.has(k)||!passable(x,y)||danger(x,y)>1||rivals.some(r=>r.alive&&r.x===x&&r.y===y))continue;
    seen.add(k);queue.push({x,y,depth:cur.depth+1,first:cur.first||[dx,dy]});
   }
  }
  return best;
 }
 const CONTINUE_BASE=60;
 const continueCost=stage=>CONTINUE_BASE+Math.floor(Math.max(0,Math.min(23,Number(stage)||0))/4)*15;
 function carryPower(actor){
  if(!actor)return null;
  return {range:Math.max(2,Math.min(9,actor.range||2)),limit:Math.max(1,Math.min(5,actor.limit||1)),
    step:Math.max(.09,Math.min(.185,actor.step||.185)),shield:Math.max(0,Math.min(2,actor.shield||0)),
    kick:Boolean(actor.kick),dash:Boolean(actor.dash),remote:Boolean(actor.remote),
    bombStyles:Array.isArray(actor.bombStyles)?actor.bombStyles.filter(x=>['classic','spark','flare','titan'].includes(x)):['classic']};
 }
 function applyCarry(actor,carry){
  if(!actor||!carry)return;
  Object.assign(actor,{range:carry.range,limit:carry.limit,step:carry.step,shield:carry.shield,
    kick:carry.kick,dash:carry.dash,remote:carry.remote,bombStyles:carry.bombStyles?.length?carry.bombStyles:['classic']});
 }
 return {humanCount,isHero,friendly,result,opponentList,BALANCE,botStep,botSpeedFloor,attackChance,pursuitChance,flankChance,thinkMultiplier,botBattleTargets,botsBattleOnly,huntStep,duelStep,continueCost,carryPower,applyCarry};
});

;

/* --- story-boss-art.js --- */
/* VYRON BOOM STREAM 1.7.0 — seis chefões premium animados em Canvas.
 * Não utiliza PNG, sprites achatados ou animação de imagem. Profundidade,
 * sombreamento, articulação, direção e contato com o solo são calculados
 * em tempo real; não altera a hitbox, as vidas nem as regras de jogo.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStoryBossArt=api;})(typeof window!=='undefined'?window:null,function(){
'use strict';
const TYPES=Object.freeze(['crab','thorn','scorpion','serpent','yeti','magma']);
const PALETTES=Object.freeze({
 crab:{dark:'#17394c',base:'#d85c70',light:'#ffa88d',shine:'#ffe5bd',glow:'#6ce9ff',eye:'#fff0ad'},
 thorn:{dark:'#17392d',base:'#457b58',light:'#92c981',shine:'#d7f5b5',glow:'#a2ff83',eye:'#edffb0'},
 scorpion:{dark:'#28233f',base:'#68559a',light:'#aa7ac2',shine:'#edc0fb',glow:'#ef80ff',eye:'#ffdf8a'},
 serpent:{dark:'#293747',base:'#5b7980',light:'#b4bb81',shine:'#fff0bd',glow:'#f2d987',eye:'#ffe3a0'},
 yeti:{dark:'#37556a',base:'#82b4d2',light:'#d8f5ff',shine:'#ffffff',glow:'#90f2ff',eye:'#ffb66d'},
 magma:{dark:'#262b35',base:'#62524b',light:'#a17059',shine:'#d6a07b',glow:'#ff813d',eye:'#fff0a0'}
});
const TAU=Math.PI*2,clamp=(x,min,max)=>Math.min(max,Math.max(min,x));
function path(ctx,points,close=true){ctx.beginPath();ctx.moveTo(points[0][0],points[0][1]);for(let i=1;i<points.length;i++)ctx.lineTo(points[i][0],points[i][1]);if(close)ctx.closePath();}
function line(ctx,points,color,width=2){ctx.strokeStyle=color;ctx.lineWidth=width;ctx.lineJoin='round';ctx.lineCap='round';path(ctx,points,false);ctx.stroke();}
function poly(ctx,points,color,stroke=null,width=1){path(ctx,points);ctx.fillStyle=color;ctx.fill();if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=width;ctx.stroke();}}
function grad(ctx,x1,y1,x2,y2,colors){const g=ctx.createLinearGradient(x1,y1,x2,y2);for(let i=0;i<colors.length;i++)g.addColorStop(i/(colors.length-1),colors[i]);return g;}
function radial(ctx,x,y,r,colors){const g=ctx.createRadialGradient(x-r*.3,y-r*.35,0,x,y,r);for(let i=0;i<colors.length;i++)g.addColorStop(i/(colors.length-1),colors[i]);return g;}
function orb(ctx,x,y,rx,ry,colors,stroke='#17232f',sw=1,rotation=0){
 ctx.beginPath();ctx.ellipse(x,y,rx,ry,rotation,0,TAU);ctx.fillStyle=Array.isArray(colors)?grad(ctx,x,y-ry,x+rx*.45,y+ry,colors):colors;ctx.fill();
 if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=sw;ctx.stroke();}
}
function spark(ctx,x,y,size,color,angle=0){ctx.save();ctx.translate(x,y);ctx.rotate(angle);poly(ctx,[[0,-size],[size*.32,-size*.22],[size,0],[size*.26,size*.26],[0,size],[-size*.32,size*.2],[-size,0],[-size*.23,-size*.25]],color);ctx.restore();}
function joint(ctx,x1,y1,x2,y2,colors,width=6,edge='#1b2730'){
 ctx.lineCap='round';ctx.lineJoin='round';ctx.beginPath();ctx.moveTo(x1,y1);ctx.lineTo(x2,y2);ctx.strokeStyle=edge;ctx.lineWidth=width+2;ctx.stroke();
 ctx.strokeStyle=grad(ctx,x1,y1-8,x2+6,y2+8,colors);ctx.lineWidth=width;ctx.stroke();
}
function armor(ctx,x,y,rx,ry,c,angle=0){orb(ctx,x,y,rx,ry,[c.shine,c.light,c.base,c.dark],c.dark,1.1,angle);}
function core(ctx,x,y,size,c,time,quality){
 const pulse=1+.09*Math.sin(time*5.7);
 ctx.save();if(quality==='high'){ctx.shadowColor=c.glow;ctx.shadowBlur=8;}
 orb(ctx,x,y,size*pulse,size*.77*pulse,[c.shine,c.glow,c.base],null);ctx.shadowBlur=0;
 orb(ctx,x-1,y-2,size*.35,size*.31,c.shine,null);ctx.restore();
}
function eyes(ctx,x,y,spread,c,facing,time,reduced=false){
 const turn=facing==='left'?-2.5:facing==='right'?2.5:0;
 const blink=!reduced&&(Math.sin(time*.72)>.995);
 for(const sign of [-1,1]){
  const px=x+sign*spread+turn;
  orb(ctx,px,y,3.6,blink?.6:4.3,'#17252c','#101c2c',1);
  orb(ctx,px,y-.35,2.6,blink?.48:3.0,c.eye,null);
  if(!blink)orb(ctx,px+turn*.21,y-.6,1.1,1.9,'#17212d',null);
 }
}
function dust(ctx,time,speed,c){
 for(let i=0;i<3;i++){
  const px=(i-1)*12+Math.sin(time*3.5+i*2)*3;
  const size=1.1+(i===1?1:0);
  orb(ctx,px,21+Math.sin(time*4+i)*1.7,size,size*.55,c.light,null);
 }
}
function shadow(ctx,quality,energy=0){
 ctx.save();ctx.translate(0,20);ctx.scale(1,.26);
 if(quality==='high'){
  const g=ctx.createRadialGradient(0,0,0,0,0,32);
  g.addColorStop(0,'rgba(0,10,20,.66)');g.addColorStop(.55,'rgba(0,18,26,.35)');g.addColorStop(1,'rgba(0,18,26,0)');
  ctx.fillStyle=g;
 }else ctx.fillStyle='rgba(0,16,26,.28)';
 ctx.beginPath();ctx.arc(0,0,27+energy*3,0,TAU);ctx.fill();ctx.restore();
}
function crab(ctx,c,t,step){
 for(const side of [-1,1]){
  for(let i=0;i<3;i++){
   const phase=Math.sin(t*5+side*i*1.6)*step*4;
   joint(ctx,side*(11+i*2),4+i*3,side*(24+i*3),9+i*4+phase,[c.shine,c.base],3.3,c.dark);
   joint(ctx,side*(24+i*3),9+i*4+phase,side*(29+i*3),17+i*.4-phase,[c.base,c.dark],2.6,c.dark);
  }
  const reach=Math.sin(t*3+side)*step*5;
  joint(ctx,side*17,-14,side*(28+reach),-20+reach,[c.light,c.base],8,c.dark);
  armor(ctx,side*(30+reach),-24+reach,10,13,c,side*.2);
  poly(ctx,[[side*(26+reach),-28+reach],[side*(39+reach),-37+reach],[side*(35+reach),-20+reach]],c.light,c.dark);
  poly(ctx,[[side*(30+reach),-19+reach],[side*(41+reach),-11+reach],[side*(34+reach),-9+reach]],c.base,c.dark);
 }
 orb(ctx,0,-9,22,21,[c.shine,c.light,c.base,c.dark],c.dark,2.0);
 // Shoulder plates and shell seams follow a curved, shaded silhouette.
 orb(ctx,0,-18,20,14,[c.shine,c.light,c.base],c.dark,1.1);
 for(const side of [-1,1])poly(ctx,[[side*4,-28],[side*12,-34],[side*18,-28],[side*13,-22]],c.base,c.dark);
 line(ctx,[[-16,-8],[-6,-4],[7,-4],[16,-10]],'#92374b',1.7);
 core(ctx,0,-15,4,c,t,'low');
 eyes(ctx,0,-22,8,c,'down',t);
}
function thorn(ctx,c,t,step){
 for(const side of [-1,1]){
  const s=side,sw=Math.sin(t*3+side)*step*5;
  joint(ctx,s*8,5,s*14,17,[c.light,c.dark],9,c.dark);
  poly(ctx,[[s*10,12],[s*18,13],[s*21,21],[s*5,20]],c.base,c.dark);
  ctx.beginPath();ctx.moveTo(s*14,-13);ctx.quadraticCurveTo(s*31,-23+sw,s*(27+sw),-38);
  ctx.lineWidth=8;ctx.strokeStyle=c.dark;ctx.stroke();ctx.lineWidth=5;ctx.strokeStyle=c.base;ctx.stroke();
  poly(ctx,[[s*(23+sw),-35],[s*(29+sw),-47],[s*(35+sw),-33]],c.light,c.dark);
  poly(ctx,[[s*(20+sw),-26],[s*(30+sw),-29],[s*(28+sw),-18]],c.shine,c.dark);
 }
 orb(ctx,0,-8,17,26,[c.light,c.base,c.dark],c.dark,2);
 // Wood grain / bark plates: not flat leaves pasted onto a sprite.
 for(const side of [-1,1]){
  poly(ctx,[[side*3,-28],[side*15,-25],[side*11,-4],[side*2,1]],side>0?'#487b52':'#5e9a63',c.dark,.7);
  line(ctx,[[side*8,-17],[side*11,-9],[side*7,7]],'#c0d99a',1.3);
 }
 poly(ctx,[[-16,-29],[-22,-38],[-7,-32],[0,-47],[8,-31],[21,-39],[15,-27]],c.light,c.dark,1.5);
 for(let i=0;i<3;i++)spark(ctx,(i-1)*10,-30-Math.sin(t*1.8+i)*3,3+i%2,c.shine);
 core(ctx,0,0,6,c,t,'high');eyes(ctx,0,-20,7,c,'down',t);
}
function scorpion(ctx,c,t,step){
 // Jointed stinger is physically articulated behind the torso.
 const sway=Math.sin(t*2.8)*8*step;
 const tail=[[10,12],[22,5],[28,-12],[21+sway,-30],[9+sway,-40]];
 for(let i=0;i<tail.length-1;i++){
  joint(ctx,...tail[i],...tail[i+1],[c.light,c.base,c.dark],8-i*.85,c.dark);
  if(i>0)armor(ctx,tail[i][0],tail[i][1],5.5-i*.6,6-i*.55,c);
 }
 poly(ctx,[[3+sway,-43],[14+sway,-51],[18+sway,-39],[7+sway,-33]],c.shine,c.dark,1.7);
 for(const side of [-1,1]){
  for(let i=0;i<3;i++){
   const x=side*(12+i*2),y=i*6-5+step*Math.sin(t*5+i+side)*3;
   joint(ctx,x,y,side*(26+i*2),5+i*4,[c.base,c.dark],4,c.dark);
   joint(ctx,side*(26+i*2),5+i*4,side*(31+i*2),19,[c.light,c.dark],2.5,c.dark);
  }
  joint(ctx,side*12,-10,side*27,-22,[c.light,c.dark],6,c.dark);
  armor(ctx,side*29,-23,8,10,c,.3*side);
  poly(ctx,[[side*27,-25],[side*38,-30],[side*35,-14]],c.shine,c.dark);
 }
 orb(ctx,0,-9,18,23,[c.shine,c.light,c.base,c.dark],c.dark,2);
 for(let i=0;i<3;i++)armor(ctx,0,-21+i*12,13-i*2,5,c);
 eyes(ctx,0,-23,7,c,'down',t);
}
function serpent(ctx,c,t,step){
 const wave=Math.sin(t*2.3)*4*step;
 // Coiled body has depth: dark rim, midtone, specular line.
 ctx.beginPath();ctx.moveTo(20,10);ctx.bezierCurveTo(39,19,33,-5,12,-4);ctx.bezierCurveTo(-7,-10,-30,23,-19,-15);
 ctx.lineCap='round';ctx.lineWidth=24;ctx.strokeStyle=c.dark;ctx.stroke();
 ctx.lineWidth=17;ctx.strokeStyle=grad(ctx,-20,-24,25,15,[c.light,c.base,c.dark]);ctx.stroke();
 ctx.lineWidth=4;ctx.strokeStyle=c.shine;ctx.stroke();
 for(let i=0;i<4;i++){
  const x=18-i*9,y=9-Math.sin(i*1.3)*4;
  line(ctx,[[x,y],[x+5,y+5]],c.dark,1.4);
 }
 joint(ctx,-17,-15,-12+wave,-33,[c.light,c.base],13,c.dark);
 orb(ctx,-12+wave,-33,20,15,[c.shine,c.light,c.base,c.dark],c.dark,2,-.1);
 poly(ctx,[[-29+wave,-37],[-38+wave,-33],[-31+wave,-27]],c.light,c.dark);
 for(const s of [-1,1])poly(ctx,[[-13+wave+s*11,-43],[-13+wave+s*12,-53],[-13+wave+s*4,-44]],c.shine,c.dark);
 line(ctx,[[-24+wave,-26],[-14+wave,-24],[-2+wave,-29]],c.dark,1.8);
 eyes(ctx,-12+wave,-36,9,c,'right',t);
}
function yeti(ctx,c,t,step){
 for(const side of [-1,1]){
  const swing=Math.sin(t*5+side)*step*5;
  joint(ctx,side*10,3,side*15,18,[c.light,c.dark],11,c.dark);
  armor(ctx,side*15,17,10,6,c);
  for(let n=0;n<3;n++)poly(ctx,[[side*(12+n*4),17],[side*(15+n*4),23],[side*(18+n*4),18]],c.shine,null);
  joint(ctx,side*17,-24,side*(27+swing),-6+Math.abs(swing),[c.shine,c.base],13,c.dark);
  armor(ctx,side*(28+swing),-4+Math.abs(swing),9,11,c);
 }
 orb(ctx,0,-7,23,28,[c.shine,c.light,c.base,c.dark],c.dark,2);
 for(const side of [-1,1]){
  poly(ctx,[[side*6,8],[side*18,3],[side*18,12],[side*8,17]],c.light);
  poly(ctx,[[side*11,-32],[side*22,-47],[side*17,-25]],c.shine,c.dark);
 }
 orb(ctx,0,-28,21,19,[c.shine,c.light,c.base],c.dark,2);
 for(let i=-2;i<=2;i++)poly(ctx,[[i*7,-13],[i*7+5,-3],[i*7+8,-14]],c.shine,null);
 orb(ctx,0,-17,9,6,[c.light,c.base],null);
 eyes(ctx,0,-29,8,c,'down',t);
}
function magma(ctx,c,t,step,quality){
 for(const side of [-1,1]){
  const lift=step*Math.sin(t*4+side)*3;
  poly(ctx,[[side*8,-1],[side*20,0],[side*24,16+lift],[side*8,17+lift]],grad(ctx,-25,0,25,20,[c.light,c.base,c.dark]),c.dark,1.5);
  poly(ctx,[[side*9,13+lift],[side*26,13+lift],[side*30,23+lift],[side*7,23+lift]],c.dark,c.base,1);
  poly(ctx,[[side*18,-27],[side*31,-26],[side*(32+step*3),-4],[side*22,0],[side*16,-12]],grad(ctx,-32,-25,32,6,[c.light,c.base,c.dark]),c.dark,1.8);
  core(ctx,side*26,-11,3.3,c,t,quality);
 }
 orb(ctx,0,-11,21,27,[c.shine,c.base,c.dark],c.dark,2);
 const facets=[
  [[-19,-20],[-4,-29],[2,-11],[-8,1]],
  [[3,-29],[17,-23],[14,-8],[1,-12]],
  [[-11,5],[1,-3],[18,5],[9,17],[-7,17]]
 ];
 facets.forEach((pts,i)=>poly(ctx,pts,i===1?c.base:i===2?'#4b4444':'#78655b',c.dark,1.0));
 // The molten core pulses through cracks cut INTO the golem's armour.
 ctx.save();if(quality==='high'){ctx.shadowColor=c.glow;ctx.shadowBlur=7;}
 line(ctx,[[-15,-13],[-7,-9],[-2,3],[8,-5],[15,-1]],c.glow,2.6);
 line(ctx,[[-6,7],[0,13],[7,9]],c.glow,2.1);
 ctx.restore();
 poly(ctx,[[-19,-31],[-23,-43],[-11,-36],[-2,-35],[8,-35],[19,-43],[18,-29],[9,-23],[-7,-23]],c.dark,c.base,1.4);
 poly(ctx,[[-18,-32],[-25,-47],[-11,-38]],c.light,c.dark);
 poly(ctx,[[18,-32],[25,-47],[11,-38]],c.light,c.dark);
 core(ctx,0,-1,5.5,c,t,quality);
 eyes(ctx,0,-28,9,c,'down',t);
}
/* Efeitos 1.7: cada chefão projeta luz, aura e movimento no próprio mundo.
 * Partículas são geradas matematicamente em tempo real (sem imagens ou arquivos externos).
 * Acessibilidade: reduz densidade e desativa oscilações ao solicitar movimento reduzido.
 */
const ELEMENTS=Object.freeze({
 crab:{name:'Marés abissais',symbol:'🌊'},thorn:{name:'Raízes vivas',symbol:'🌿'},
 scorpion:{name:'Ferrão de cristal',symbol:'🔮'},serpent:{name:'Miragem do eclipse',symbol:'🌘'},
 yeti:{name:'Nevasca cristalina',symbol:'❄️'},magma:{name:'Coração de magma',symbol:'🌋'}
});
function aura(ctx,id,c,t,quality,reduced,attacking){
 if(quality==='low')return;
 ctx.save();
 const intensity=attacking?1:.44;
 // Iluminação radial no chão, que reage à habilidade mas não altera o cenário ou a hitbox.
 ctx.translate(0,21);ctx.scale(1,.34);
 const light=ctx.createRadialGradient(0,0,1,0,0,47);
 light.addColorStop(0,c.glow+(attacking?'77':'44'));
 light.addColorStop(.62,c.glow+'22');light.addColorStop(1,c.glow+'00');
 ctx.fillStyle=light;ctx.beginPath();ctx.arc(0,0,47,0,TAU);ctx.fill();
 ctx.strokeStyle=c.glow;ctx.globalAlpha=.36*intensity;ctx.lineWidth=1.7;
 for(let ring=0;ring<2;ring++){ctx.beginPath();ctx.ellipse(0,0,23+ring*11,19+ring*7,0,0,TAU);ctx.stroke();}
 ctx.restore();
 if(reduced)return;
 const count=quality==='high'?(attacking?8:5):3;
 ctx.save();
 for(let i=0;i<count;i++){
  const phase=i/count*TAU+t*(attacking?1.3:.53)*(i%2?1:-1);
  const rr=25+(i%3)*3+Math.sin(t*2.1+i)*2;
  const px=Math.cos(phase)*rr,py=-13+Math.sin(phase)*8-((t*.45+i*.37)%1)*15;
  const alpha=(.18+.3*(1-((t*.45+i*.37)%1)))*intensity;
  ctx.globalAlpha=alpha;ctx.fillStyle=i%3===0?c.shine:c.glow;
  if(id==='yeti'||id==='scorpion'||id==='thorn')spark(ctx,px,py,1.5+(i%2)*.8,c.glow,phase);
  else orb(ctx,px,py,1.5+(i%2),2.3,c.glow,null);
 }
 ctx.restore();
}
function impact(ctx,id,c,t,reduced,quality){
 if(reduced||quality==='low')return;
 const alpha=.25+.22*(.5+.5*Math.sin(t*11));
 ctx.save();ctx.globalAlpha=alpha;ctx.strokeStyle=c.glow;ctx.lineWidth=2;
 if(id==='magma'){
  // Fissuras de lava e rochas emergindo do chão.
  for(const side of [-1,1]){
   line(ctx,[[side*10,19],[side*19,23],[side*27,20],[side*38,25]],c.glow,1.9);
   spark(ctx,side*28,-33+Math.sin(t*3+side)*4,3,c.glow,t);
  }
 }else if(id==='yeti'){
  for(const side of [-1,1])poly(ctx,[[side*18,20],[side*27,7],[side*31,23]],c.shine,c.glow,.8);
 }else if(id==='scorpion'){
  ctx.beginPath();ctx.arc(0,-12,37,-Math.PI*.85,-Math.PI*.15);ctx.stroke();
 }else if(id==='crab'){
  ctx.beginPath();ctx.ellipse(0,19,39,8,0,Math.PI,TAU);ctx.stroke();
 }else if(id==='serpent'){
  for(let i=0;i<3;i++)spark(ctx,-28+i*28,-37+Math.sin(t*2+i)*6,2.2,c.shine,t+i);
 }else{
  for(const side of [-1,1])poly(ctx,[[side*18,14],[side*31,-6],[side*28,16]],c.base,c.glow,.7);
 }
 ctx.restore();
}
function draw(ctx,kind='crab',time=0,facing='down',hurt=false,options={}){
 if(!ctx)return false;
 const id=TYPES.includes(kind)?kind:'crab',c=PALETTES[id],t=Number.isFinite(time)?time:0;
 const reduced=!!options.reduced,quality=options.quality==='low'?'low':options.quality==='medium'?'medium':'high';
 const moving=!!options.moving,energy=moving?clamp(Number(options.intensity)||.7,0,1):.12;
 const step=reduced?0:energy,pace=Math.sin(t*7.0),lean=reduced?0:Math.sin(t*3.7)*.022*step;
 ctx.save();
 aura(ctx,id,c,t,quality,reduced,!!options.attacking);
 shadow(ctx,quality,step);
 if(!reduced&&quality==='high'&&id==='magma')for(let i=0;i<3;i++){
  const rise=(t*.7+i*.37)%1; spark(ctx,Math.sin(i*3.9+t)*17,-17-rise*29,1.4+(1-rise)*1.8,c.glow,t+i);
 }
 if(!reduced&&quality!=='low'&&id==='thorn')for(let i=0;i<2;i++){
  spark(ctx,Math.sin(t*1.1+i*4)*24,-26+Math.cos(t*1.2+i*3)*8,1.5,c.glow,t*.4);
 }
 if(moving&&!reduced&&quality!=='low')dust(ctx,t,step,c);
 ctx.translate(0,(reduced?0:Math.sin(t*2.4)*.85)+(moving?Math.abs(pace)*1.3*step:0));
 ctx.rotate(lean);
 // Front/back share the same silhouette, but asymmetric gaze follows facing.
 if(facing==='left'){ctx.scale(-1,1);}
 switch(id){
  case 'crab':crab(ctx,c,t,step);break;
  case 'thorn':thorn(ctx,c,t,step);break;
  case 'scorpion':scorpion(ctx,c,t,step);break;
  case 'serpent':serpent(ctx,c,t,step);break;
  case 'yeti':yeti(ctx,c,t,step);break;
  default:magma(ctx,c,t,step,quality);
 }
 if(options.attacking)impact(ctx,id,c,t,reduced,quality);
 if(options.shield){ctx.globalAlpha=.62+.16*Math.sin(t*7);ctx.strokeStyle=c.glow;ctx.lineWidth=1.9;
  ctx.beginPath();ctx.ellipse(0,-12,33,37,0,0,TAU);ctx.stroke();ctx.globalAlpha=1;
 }
 if(hurt){
  ctx.globalAlpha=.16+.08*Math.sin(t*7.2);
  orb(ctx,0,-16,23,27,'#fff1c4',null);ctx.globalAlpha=1;
 }
 if(options.attacking&&!reduced){
  const u=.45+.4*Math.sin(t*11);ctx.globalAlpha=u;
  spark(ctx,0,-46,4,c.glow,t*2);ctx.globalAlpha=1;
 }
 ctx.restore();return true;
}
return Object.freeze({TYPES,palettes:PALETTES,elements:ELEMENTS,draw,version:'procedural-3-stream'});
});

;

/* --- player-side-art.js --- */
/* Melhorias puramente visuais das silhuetas laterais (sem alteração de colisão). */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaSideArt=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 function draw(ctx,animal,facing,time=0,moving=false,skin='classic',reduced=false){
  if(facing!=='left'&&facing!=='right')return false;
  const sign=facing==='right'?1:-1;
  const wave=moving&&!reduced?Math.sin(time*12)*2:0;
  const hop=moving&&!reduced?Math.abs(Math.sin(time*12))*1.8:0;
  ctx.save();ctx.scale(sign,1);ctx.lineCap='round';ctx.lineJoin='round';ctx.strokeStyle='#243149';ctx.lineWidth=1.7;
  const fur={hamster:'#ebad83',fox:'#df8f5c',rabbit:'#f7d8dc',cat:'#c2b2ad',mascot:'#f5d59b'}[animal]||'#f3c8a5';
  // Uma única face em perfil e focinho saliente na direção da caminhada.
  ctx.fillStyle='#fff3df';ctx.beginPath();ctx.ellipse(15,-13-hop*.08,7.2,5.2,-.22,0,Math.PI*2);ctx.fill();ctx.stroke();
  ctx.fillStyle='#273449';ctx.beginPath();ctx.ellipse(8,-19,2.5,4,0,0,Math.PI*2);ctx.fill();
  ctx.fillStyle='#fff';ctx.beginPath();ctx.arc(8.7,-20,1.1,0,Math.PI*2);ctx.fill();
  ctx.fillStyle=animal==='fox'?'#343342':'#875e67';ctx.beginPath();ctx.arc(21,-13,2.4,0,Math.PI*2);ctx.fill();
  ctx.strokeStyle='#9a5c67';ctx.lineWidth=1.4;ctx.beginPath();ctx.arc(14,-8,3,0,Math.PI*.85);ctx.stroke();
  if(animal==='fox'||animal==='cat'){
   // Cauda em perfil, desenhada discretamente atrás do personagem.
   ctx.strokeStyle=fur;ctx.lineWidth=6;ctx.beginPath();ctx.moveTo(-14,8-hop*.08);ctx.quadraticCurveTo(-27+wave,2-hop*.2,-24+wave,-8);ctx.stroke();
   ctx.strokeStyle=animal==='fox'?'#fff8ec':'#e6d9d2';ctx.lineWidth=4;ctx.beginPath();ctx.moveTo(-23+wave,-5);ctx.lineTo(-24+wave,-10);ctx.stroke();
  }
  // Braço de perfil, distinto dos dois braços frontais na planilha.
  ctx.fillStyle=fur;ctx.beginPath();ctx.ellipse(11,4,5.2,8,-.33+wave*.05,0,Math.PI*2);ctx.fill();ctx.stroke();
  // Lateral 2.3.23: passos alternados, pés com volume, bochecha e focinho alinhados ao rumo.
  const step=moving&&!reduced?Math.sin(time*12):0;
  ctx.fillStyle=animal==='mascot'?'#404b67':'#5c667b';ctx.strokeStyle='#263447';ctx.lineWidth=1.5;
  for(const [bx,offset] of [[-8,step],[6,-step]]){ctx.beginPath();ctx.ellipse(bx+offset*4,18-Math.max(0,offset)*2,7,4,offset*.19,0,6.283);ctx.fill();ctx.stroke();}
  if(animal==='rabbit'){ctx.strokeStyle='#f9dadf';ctx.lineWidth=5;ctx.beginPath();ctx.moveTo(5,-35);ctx.quadraticCurveTo(8+step*3,-55-hop*.35,12,-47);ctx.stroke();ctx.beginPath();ctx.moveTo(0,-34);ctx.quadraticCurveTo(2-step*2,-52-hop*.2,7,-46);ctx.stroke();}
  ctx.fillStyle='#f5c9b9';ctx.globalAlpha=.65;ctx.beginPath();ctx.ellipse(10,-10,4,2.7,0,0,6.283);ctx.fill();ctx.globalAlpha=.45;ctx.beginPath();ctx.ellipse(6,-6,2.1,1.3,0,0,6.283);ctx.fill();
  ctx.restore();return true;
 }
 return {draw};
});

;

/* --- character-v3.js --- */
/* VYRON BOOM ARENA 4.0.0 — personagens originais vetoriais 2.5D.
   Somente apresentação: sem alterações de velocidade, colisões ou poderes.
   Compatível com qualidade baixa e movimento reduzido (renderizador antigo como fallback). */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaHeroV3=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const TAU=Math.PI*2;
 const SPECIES=Object.freeze(['hamster','rabbit','fox','cat']);
 const FACING=Object.freeze(['down','left','right','up']);
 const PALETTES=Object.freeze({
  hamster:['#f1a45f','#ffe1a7','#bd6538','#fff4d9'],
  rabbit:['#e9d7ed','#fff6fe','#ac91c8','#ffadc2'],
  fox:['#ed8243','#ffcf89','#a94e31','#fff3de'],
  cat:['#9eafc3','#ebeffb','#687e98','#f9d5c8']
 });
 const clamp=(n,a,b)=>Math.max(a,Math.min(b,Number.isFinite(n)?n:a));
 const SKINS={classic:0,mint:1,sunset:2,galaxy:3,gold:4};
 function palette(species,skin='classic'){
  const name=SPECIES.includes(species)?species:'hamster',p=PALETTES[name].slice();
  // Premium skins reuse palette filters externally so gameplay & existing purchases stay untouched.
  const base={mint:['#80dbc3','#d2fff0','#468c80','#f3fffd'],sunset:['#e58e76','#ffdaaa','#975775','#fff4dd'],galaxy:['#9886cf','#e4ceff','#625f9c','#ffe5f9'],gold:['#ebbe54','#fff6bc','#af7f36','#fff9e6']}[skin];
  return base||p;
 }
 function animation(species,time=0,moving=false,pose=null,reduced=false,quality='auto'){
  const t=Number.isFinite(time)?time:0,active=moving&&!reduced&&quality!=='low';
  const freq={hamster:13.5,rabbit:10.5,fox:12.2,cat:9.8}[species]||12;
  const stride=active?Math.sin(t*freq):0;
  const canter=active?Math.sin(t*freq*2)*.35:0;
  const bounce=active?-Math.abs(stride)*({rabbit:3.6,fox:1.9,cat:1.35,hamster:2.2}[species]||1.8)-Math.abs(canter)*.4:0;
  const breathe=!reduced&&quality!=='low'?Math.sin(t*2.1)*.7:0;
  const victory=pose?.kind==='victory'&&!reduced&&quality!=='low'?Math.abs(Math.sin(t*8)):0;
  const blink=!reduced&&quality!=='low'&&((t+{hamster:0,rabbit:.9,fox:1.6,cat:2.5}[species])%4.5)<.11;
  // Micro-acting unique to each animal, without changing any game statistics.
  const amplitude={hamster:.052,rabbit:.034,fox:.082,cat:.043}[species]||.035;
  const lean=active?Math.sin(t*freq)*amplitude:0;
  const squash=active?Math.abs(stride)*({hamster:.03,rabbit:.055,fox:.018,cat:.014}[species]||.02):0;
  const cheer=pose?.kind==='victory'||pose?.kind==='pickup';
  const armWave=cheer&&!reduced&&quality!=='low'?Math.sin(t*9)*.7:0;
  const surprise=pose?.kind==='pickup'&&!reduced&&quality!=='low'?Math.max(0,1-(pose?.progress||0))*.12:0;
  return {stride,canter,bounce,breathe,victory,blink,lean,squash,armWave,surprise,ear:(!reduced&&quality!=='low')?Math.sin(t*(active?7:5))*2.1:0,tail:(!reduced&&quality!=='low')?Math.sin(t*(active?11:2.5))*.42:0};
 }
 function draw(ctx,opts={}){
  const species=SPECIES.includes(opts.animal)?opts.animal:'hamster';
  const facing=FACING.includes(opts.facing)?opts.facing:'down';
  const skin=opts.skin||'classic';const p=palette(species,skin);
  const motion=animation(species,opts.time,!!opts.moving,opts.pose,!!opts.reduced,opts.quality);
  const flip=facing==='left',side=flip||facing==='right',back=facing==='up';
  const ellipse=(x,y,rx,ry,fill,stroke=null,sw=1.5,rot=0)=>{
   ctx.beginPath();ctx.ellipse(x,y,rx,ry,rot,0,TAU);ctx.fillStyle=fill;ctx.fill();
   if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=sw;ctx.stroke();}
  };
  const poly=(points,fill,stroke='#334253',sw=1.7)=>{
   ctx.beginPath();points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y));ctx.closePath();ctx.fillStyle=fill;ctx.fill();
   if(stroke){ctx.lineWidth=sw;ctx.strokeStyle=stroke;ctx.stroke();}
  };
  const ink='#293948',dark=p[2];
  const shade=(x,y,rx,ry,c1,c2)=>{
   if(opts.quality==='low'){ellipse(x,y,rx,ry,c1);return;}
   const g=ctx.createRadialGradient(x-rx*.35,y-ry*.5,2,x+rx*.16,y+ry*.16,Math.max(rx,ry)*1.7);
   g.addColorStop(0,c1);g.addColorStop(1,c2);ellipse(x,y,rx,ry,g,ink,1.8);
  };
  const ear=(x,y,rx,ry,angle,inside)=>{
    ctx.save();ctx.translate(x,y);ctx.rotate(angle);ellipse(0,0,rx,ry,p[0],ink,1.8);ellipse(0,-1,Math.max(2,rx*.55),ry*.69,inside||p[3],null);ctx.restore();
  };
  ctx.save();ctx.lineCap='round';ctx.lineJoin='round';
  // Right-facing coordinate system makes the left/right profile truly mirrored.
  if(flip)ctx.scale(-1,1);
  const s=motion.stride,v=motion.victory,canter=motion.canter||0;
  ctx.translate(0,motion.bounce-v*3);ctx.rotate(motion.lean);ctx.scale(1+motion.squash,1-motion.squash);
  const tailX=side?-16:-13;
  if(species==='fox'||species==='cat'){
   ctx.save();ctx.translate(tailX,6);ctx.rotate(motion.tail+(back?-.4:0));
   ctx.beginPath();ctx.moveTo(0,0);ctx.bezierCurveTo(-15,-1,-25,-19,-17,-26);ctx.bezierCurveTo(-4,-21,-6,-9,2,6);ctx.closePath();ctx.fillStyle=species==='fox'?p[0]:p[2];ctx.fill();ctx.lineWidth=1.8;ctx.strokeStyle=ink;ctx.stroke();
   if(species==='fox')ellipse(-17,-23,4,6,p[3],null);
   ctx.restore();
  } else if(species==='rabbit')ellipse(-12,9,5,6,p[3],ink,1.3);
  // Alternating boots remain clearly visible when seen from the side.
  for(let i=0;i<2;i++){
   const phase=(i?-s:s)+canter*.5;
   const dx=(side?[-8,8]:[-9,9])[i]+phase*5.5;
   const dy=16; // y remains finite for reduced motion
   ellipse(dx,dy-Math.max(0,phase)*4.1,7.6,4.5,species==='rabbit'?'#55729d':'#475e7a',ink,1.5,phase*.14);
   ellipse(dx+1,dy-2-Math.max(0,phase)*4.1,4.1,1.45,'#d7e8f5',null);
  }
  // Torso and costume with separate highlights and thick arcade outline.
  shade(0,5+motion.breathe*.25,14.5,15.2,p[0],p[2]);
  ellipse(side?4:0,8,10,9,p[1],null);
  poly([[-7,3],[7,3],[6,11],[-7,11]],'#36627b',null);
  ellipse(0,5,4.2,2.8,'#83f1e2',null);
  // Arms lead opposite the stride.
  for(let i=0;i<2;i++){
   const x=i?-13:13,dx=(i?1:-1)*(s*2.8+canter*.9);
   const armRaise=motion.armWave*(i?1:-1)*4;
   ellipse(x+dx,4+(i?-s:s)*3.4-armRaise,5.6,7.3,p[0],ink,1.4,(i?-.17:.17)+s*.16+motion.armWave*.2);
   ellipse(x+dx,9+(i?-s:s)*3-armRaise,4.9,4.2,p[3],ink,1.2);
  }
  // Distinct silhouette: rabbit ears, fox/cat triangles and hamster round ears.
  if(species==='rabbit'){
   ear(side?-8:-10,-36+motion.ear*.2,6,16,-.16+motion.ear*.035,p[3]);
   ear(side?5:10,-36-motion.ear*.2,6,17,.18-motion.ear*.035,p[3]);
  } else if(species==='hamster'){
   ear(side?-10:-12,-29,8.2,8.2,-.16,'#f6b6ae');
   ear(side?9:12,-29,8.2,8.2,.18,'#f6b6ae');
  } else {
   for(const x of [-11,11]){
    poly([[x-8,-29],[x-4,-46+motion.ear*.3],[x+9,-30]],p[0]);
    poly([[x-4,-31],[x-2,-39],[x+5,-31]],species==='fox'?'#ffa985':'#e7a9bb',null);
   }
  }
  const hx=side?3:0;
  shade(hx,-18,side?17.5:18.5,side?18.0:18.7,p[1],dark);
  // Subtle hair tufts / forehead shapes unique to each species.
  if(species==='fox')poly([[hx-5,-32],[hx-1,-39],[hx+4,-32]],p[0],null);
  if(species==='cat'){
   ctx.strokeStyle=p[2];ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(hx-3,-33);ctx.lineTo(hx-1,-28);ctx.lineTo(hx+2,-33);ctx.stroke();
  }
  if(back){
   ellipse(0,-20,12,10,p[2],null);ellipse(0,-21,7,5,p[0],null);
   ctx.strokeStyle=p[3];ctx.lineWidth=2.2;ctx.beginPath();ctx.moveTo(-7,-12);ctx.lineTo(-4,-4);ctx.moveTo(7,-12);ctx.lineTo(4,-4);ctx.stroke();
  } else if(side){
   // Only one eye and a protruding nose are shown in profile.
   ellipse(17,-14,species==='fox'?10:8,6,p[3],ink,1.1,-.16);
   if(species==='hamster')ellipse(8,-12,7.5,6.3,'#ffd2ab',null);
   if(species==='rabbit')ellipse(13,-10,5.1,5,p[3],null);
   if(!motion.blink){ellipse(10,-22,4.2,5.8,'#fafcff',ink,1.1);ellipse(11.4,-22,2.15,4,'#25394b',null);ellipse(12,-23.7,1.0,1.4,'white',null);}
   else{ctx.strokeStyle=ink;ctx.lineWidth=2.1;ctx.beginPath();ctx.moveTo(8,-21);ctx.lineTo(13,-21);ctx.stroke();}
   ellipse(species==='fox'?26:23,-14,3,2.5,'#3c3b52',null);
   ctx.strokeStyle='#895a61';ctx.lineWidth=1.3;ctx.beginPath();ctx.arc(18,-10,3,.05,Math.PI*.82);ctx.stroke();
   if(species==='cat'){
    ctx.strokeStyle=p[3];ctx.lineWidth=1.1;for(let i=-1;i<=1;i++){ctx.beginPath();ctx.moveTo(19,-11+i*2);ctx.lineTo(30,-12+i*3);ctx.stroke();}
   }
  }else{
   if(species==='hamster')for(const x of [-13,13])ellipse(x,-12,6.5,5.5,'#ffd1a3',null);
   ellipse(0,-12,species==='fox'?12:9,6,p[3],null);
   for(const x of [-8,8]){
    if(motion.blink){ctx.lineWidth=2.1;ctx.strokeStyle=ink;ctx.beginPath();ctx.moveTo(x-3,-20);ctx.quadraticCurveTo(x,-18,x+3,-20);ctx.stroke();}
    else{ellipse(x,-21,4,5.6,'#ffffff',ink,1.2);ellipse(x+.8,-20.5,2.1,3.8,'#253848',null);ellipse(x+.1,-22.2,.95,1.5,'#fff',null);}
   }
   ellipse(0,-12,species==='rabbit'?2.2:3.2,2.5,species==='rabbit'?'#d87895':'#414054',null);
   ctx.strokeStyle='#955764';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,-8,3.1,0,motion.surprise?TAU:Math.PI);ctx.stroke();
   if(species==='cat')for(const sgn of [-1,1])for(let i=-1;i<=1;i++){
     ctx.strokeStyle=p[3];ctx.lineWidth=1.15;ctx.beginPath();ctx.moveTo(sgn*7,-11+i*2);ctx.lineTo(sgn*22,-13+i*4);ctx.stroke();
   }
  }
  // Per-character expression, cartoon blush and a subtle chest badge.
  if(!back){ellipse(side?2:-13,-10,3.3,2.3,'#f6a5a0',null);ellipse(side?4:12,-8,1.4,1,'#fff6de',null);}
  if(motion.victory>.05){
   ctx.save();ctx.globalAlpha=.25+motion.victory*.5;ctx.strokeStyle='#ffe98d';ctx.lineWidth=2;
   for(let i=0;i<3;i++){const x=-22+i*22,y=-43+(i%2)*8;ctx.beginPath();ctx.moveTo(x-3,y);ctx.lineTo(x+3,y);ctx.moveTo(x,y-3);ctx.lineTo(x,y+3);ctx.stroke();}
   ctx.restore();
  }
  ctx.restore();return true;
 }
 let memoryPreference=true;
 function enabled(){try{if(typeof localStorage==='undefined')return memoryPreference;const stored=localStorage.getItem('vyron-character-style-v3');return stored===null?memoryPreference:stored!=='classic';}catch(_){return memoryPreference;}}
 function setEnabled(value){memoryPreference=Boolean(value);try{if(typeof localStorage!=='undefined')localStorage.setItem('vyron-character-style-v3',memoryPreference?'new':'classic');}catch(_){}return enabled();}
 return Object.freeze({SPECIES,FACING,PALETTES,palette,animation,draw,enabled,setEnabled});
});

;

/* --- mount-art.js --- */
/* Alpha 2.3.24 — montarias animadas, 100% cosméticas e sem arquivos de imagem extras.
   Um único relógio determinístico anima o corpo, as patas, as asas e a comemoração.
   A física e a hitbox são sempre as do personagem, controladas pelo jogo/servidor. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaMountArt=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const IDS=Object.freeze(['none','turtle','wolf','griffin','dragon','storm-wolf','lava-dragon','void-griffin']);
 const BASE=Object.freeze({'storm-wolf':'wolf','lava-dragon':'dragon','void-griffin':'griffin'});
 const valid=id=>IDS.includes(id)?id:'none';
 const STORY_SPRINT_COOLDOWN=10;
 const COLORS=Object.freeze({turtle:'#9af8ac',wolf:'#a7eaff',griffin:'#ffe4a0',dragon:'#ff9b91','storm-wolf':'#65dafa','lava-dragon':'#ff964c','void-griffin':'#ae8eff'});
 const auraColor=id=>COLORS[valid(id)]||'#d1f5ff';
 function sprintRemaining(c,time){return Math.max(0,STORY_SPRINT_COOLDOWN-((Number(time)||0)-(Number(c?.mountSprintLast??-100))));}
 function canSprint(c,time,soloStory=false){return !!(soloStory&&c&&c.alive!==false&&valid(c.mount)!=='none'&&sprintRemaining(c,time)<=0);}
 const TAU=Math.PI*2;
 const presets=Object.freeze({
  turtle:Object.freeze({gait:7.4,lift:1.1,rider:-8.3}),
  wolf:Object.freeze({gait:13.4,lift:2.5,rider:-9.4}),
  griffin:Object.freeze({gait:11.0,lift:2.1,rider:-10.2}),
  dragon:Object.freeze({gait:9.4,lift:2.5,rider:-10.6})
 });
 function motion(id,time=0,moving=false,pose='idle',quality='auto',reduced=false){
  const mount=valid(id),cfg=presets[BASE[mount]||mount];
  if(!cfg)return {mount:'none',stride:0,bob:0,tail:0,wing:0,head:0,celebration:0,riderY:0};
  const t=Number.isFinite(time)?time:0;
  const enabled=!reduced&&quality!=='low';
  const phase=t*cfg.gait;
  const stride=enabled&&moving?Math.sin(phase):0;
  const celebration=enabled&&pose==='victory'?Math.abs(Math.sin(t*7.8)):0;
  const sprint=enabled&&pose==='dash'?1:0;
  const plant=enabled&&pose==='plant'?1:0;
  const bob=enabled?(-cfg.lift*Math.abs(stride)-celebration*3.6-sprint*2+plant*1.6+.45*Math.sin(t*2.2)):0;
  const tail=enabled?(moving?Math.sin(phase*.72)*.65:Math.sin(t*2.1)*.25):0;
  const wing=enabled?(moving?Math.sin(phase*.85)*.34:Math.sin(t*2.3)*.13)+celebration*.52+sprint*.46:0;
  const head=enabled?(moving?Math.sin(phase+.8)*1.5:Math.sin(t*2.1)*.6)-celebration*1.6:0;
  return {mount,stride,bob,tail,wing,head,celebration,sprint,plant,riderY:cfg.rider+bob-celebration*1.2};
 }
 function riderOffsetY(id,time=0,moving=false,pose='idle',quality='auto',reduced=false){
  return motion(id,time,moving,pose,quality,reduced).riderY;
 }
 function draw(ctx,{mount='none',time=0,moving=false,facing='right',quality='auto',reduced=false,pose='idle'}={}){
  const selected=valid(mount),id=BASE[selected]||selected;if(id==='none')return false;
  const m=motion(id,time,moving,pose,quality,reduced),sign=facing==='left'?-1:1;
  const oval=(x,y,rx,ry,fill,stroke='#263749',width=1.6)=>{
   ctx.beginPath();ctx.ellipse(x,y,rx,ry,0,0,TAU);ctx.fillStyle=fill;ctx.fill();
   if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=width;ctx.stroke();}
  };
  const path=(points,fill,stroke='#263749',width=1.6)=>{
   ctx.beginPath();points.forEach(([x,y],i)=>i?ctx.lineTo(x,y):ctx.moveTo(x,y));ctx.closePath();ctx.fillStyle=fill;ctx.fill();
   if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=width;ctx.stroke();}
  };
  const leg=(x,front,color)=>{
   const s=m.stride*(front?1:-1);
   ctx.save();ctx.translate(x,11);ctx.rotate(s*.23);
   oval(0,5,5,8,color);oval(2,10,6,3.2,'#36465b');ctx.restore();
  };
  ctx.save();ctx.lineJoin='round';ctx.lineCap='round';
  // A sombra não acompanha o salto: ajuda a perceber o apoio no chão.
  oval(0,21,22,3.2,'#06151e78',null);
  ctx.translate(0,m.bob);ctx.scale(sign,1);
  if(id==='turtle'){
   leg(-14,false,'#3e9b6d');leg(14,true,'#3e9b6d');
   ctx.save();ctx.translate(-19,6);ctx.rotate(m.tail*.17);path([[-2,0],[-12,-4],[-4,7]],'#5cae78');ctx.restore();
   oval(0,8,22,13,'#237b59');oval(0,3.6,18.8,12.5,'#67cf98','#1f654b',2);
   for(const x of [-10,2,11]){ctx.strokeStyle='#baf6b2';ctx.lineWidth=1.65;ctx.beginPath();ctx.moveTo(x,-3);ctx.lineTo(x+4,10);ctx.stroke();}
   oval(21,8+m.head,8,7,'#9deebb');oval(23,5+m.head,2.2,2.5,'#17384b',null);
   path([[27,10+m.head],[30,12+m.head],[25,12+m.head]],'#f1f7de',null);
 }else if(id==='wolf'){
   leg(-13,false,'#8098b5');leg(13,true,'#8098b5');
   ctx.save();ctx.translate(-20,6);ctx.rotate(m.tail*.33);path([[0,0],[-17,-12],[-9,4]],'#c1dff0');ctx.restore();
   oval(-1,7,21,11,'#a0cbdc');path([[9,4],[12,-11],[17,-5],[24,-16],[28,-4],[30,8],[16,13]],'#d1efff');
   oval(21,3+m.head,10,8,'#e2f6fc');oval(24,1+m.head,2.2,2.4,'#244359',null);
   oval(31,8+m.head,2.5,2,'#294157',null);
   path([[14,-1],[17,4],[20,-2]],'#f7f5ff',null);
 }else if(id==='griffin'){
   leg(-13,false,'#b77b45');leg(13,true,'#b77b45');
   ctx.save();ctx.translate(-19,8);ctx.rotate(m.tail*.4);path([[0,0],[-17,-11],[-17,-4],[-6,5]],'#d19f64');ctx.restore();
   ctx.save();ctx.translate(-6,-3);ctx.rotate(-m.wing);
   path([[-4,5],[-16,-23],[0,-15],[7,-29],[12,-8],[3,9]],'#fbd39a');
   path([[-8,-4],[-11,-17],[0,-8]],'#ffefd0',null);ctx.restore();
   oval(0,8,20,11,'#edb76b');path([[10,5],[14,-14],[21,-7],[27,4],[23,11]],'#fff3d4');
   oval(22,5+m.head,8,8,'#fff1ca');oval(24,2+m.head,2.1,2.3,'#334758',null);
   path([[28,6],[36,9],[28,12]],'#ed933b');
 }else if(id==='dragon'){
   leg(-12,false,'#9d3e59');leg(12,true,'#9d3e59');
   ctx.save();ctx.translate(-17,6);ctx.rotate(m.tail*.34);path([[0,0],[-25,-12],[-20,1],[-11,5]],'#b34b65');ctx.restore();
   ctx.save();ctx.translate(-9,-1);ctx.rotate(-m.wing);
   path([[0,7],[-19,-26],[-7,-21],[4,-31],[13,-6],[7,6]],'#e86a7d');
   path([[-11,-16],[-3,-11],[3,-20],[7,-5]],'#ff9b9a',null);ctx.restore();
   oval(0,7,20,12,'#ac3450');oval(0,4,17.5,10,'#db6477');
   path([[9,2],[15,-14],[23,-12],[28,1],[30,8],[20,12]],'#e57385');
   path([[12,-11],[14,-21],[18,-12]],'#ffe0a5');path([[23,-11],[26,-22],[29,-9]],'#ffe0a5');
   oval(26,3+m.head,2.6,3.0,'#ffe4a6',null);oval(27,3+m.head,1,1.5,'#263443',null);
   // Um pequeno sopro de magia aparece apenas na vitória; não é fogo de colisão.
   if(m.celebration&&quality!=='low'){
    ctx.globalAlpha=.32+.6*m.celebration;
    oval(34+m.celebration*8,6+m.head,3.5+m.celebration*2.3,2.8,'#ffca67',null);
    oval(38+m.celebration*9,4+m.head,2.2,1.9,'#ffeaa3',null);ctx.globalAlpha=1;
   }
  }
  if(selected!==id){
    const color=auraColor(selected);ctx.strokeStyle=color;ctx.lineWidth=2.8;ctx.globalAlpha=.84;
    ctx.beginPath();ctx.ellipse(0,4,19,10,0,0,TAU);ctx.stroke();
    for(let i=0;i<3;i++){const a=i*TAU/3+time*1.2,x=22*Math.cos(a),y=7+10*Math.sin(a);oval(x,y,2.2,3.2,color,null);}
    ctx.globalAlpha=1;
  }
  // Sela comum aos quatro tipos, sempre sob os pés do cavaleiro.
  oval(-3,0,12,3.6,'#6c4b6e','#fff0ba',1.25);
  if((m.sprint||m.plant)&&quality!=='low'){
    ctx.save();ctx.globalAlpha=m.sprint?.75:.38;ctx.strokeStyle=auraColor(id);ctx.lineWidth=m.sprint?3:1.7;
    for(let j=0;j<3;j++){const y=12-j*9;ctx.beginPath();ctx.moveTo(-26-j*5,y);ctx.lineTo(-39-j*7,y+1);ctx.stroke();}ctx.restore();
  }
  if(m.celebration>0&&quality!=='low'){
   ctx.globalAlpha=Math.min(.8,m.celebration*.9);
   ctx.strokeStyle=id==='turtle'?'#c9ffb0':id==='wolf'?'#9cf0ff':id==='griffin'?'#fff4a6':'#ffb59a';ctx.lineWidth=1.65;
   // Apenas quatro brilhos geométricos: nenhum sistema de partículas acumulativo.
   for(let i=0;i<4;i++){
    const x=(i%2?1:-1)*(19+5*Math.sin(time*4+i)),y=-11-(i>>1)*12;
    ctx.beginPath();ctx.moveTo(x-3,y);ctx.lineTo(x+3,y);ctx.moveTo(x,y-3);ctx.lineTo(x,y+3);ctx.stroke();
   }
   ctx.globalAlpha=1;
  }
  ctx.restore();return true;
 }
 return {IDS,valid,motion,riderOffsetY,draw,auraColor,canSprint,sprintRemaining,STORY_SPRINT_COOLDOWN};
});

;

/* --- arena-abilities.js --- */
/* VYRON 2.3.0 - shared, deterministic ability and portal rules. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaAbilities=api;})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const DASH_COOLDOWN=5.5, REMOTE_MIN_AGE=.30, PORTAL_COOLDOWN=1.2;
  function dashPath(tiles,bombs,x,y,dx,dy,steps=2){
    if(Math.abs(dx)+Math.abs(dy)!==1)return [];
    const path=[];
    for(let i=1;i<=steps;i++){
      const nx=x+dx*i,ny=y+dy*i;
      if(tiles[ny]?.[nx]!==0||bombs.some(b=>b.x===nx&&b.y===ny))break;
      path.push({x:nx,y:ny});
    }
    return path;
  }
  function portalAt(portals,x,y){return (portals||[]).find(p=>p.x===x&&p.y===y)||null;}
  function portalDestination(portals,x,y){const p=portalAt(portals,x,y);return p?{x:p.toX,y:p.toY,channel:p.channel}:null;}
  /** Move a sliding bomb one cell. If the cell is a portal, transfer it atomically to
   * its paired cell only when that destination is free. The bomb retains velocity
   * and fuse. A blocked portal stops the bomb at the entrance, never inside a wall. */
  function slideBombStep(bomb,portals,dx,dy,canOccupy){
    if(Math.abs(dx)+Math.abs(dy)!==1)return {moved:false,teleported:false};
    const nx=bomb.x+dx,ny=bomb.y+dy;
    if(!canOccupy(nx,ny))return {moved:false,teleported:false};
    const dest=portalDestination(portals,nx,ny);
    const source={x:nx,y:ny};
    bomb.x=nx;bomb.y=ny;
    if(dest){
      if(!canOccupy(dest.x,dest.y))return {moved:true,teleported:false,blockedPortal:true,source};
      bomb.x=dest.x;bomb.y=dest.y;
      return {moved:true,teleported:true,source,destination:{x:dest.x,y:dest.y}};
    }
    return {moved:true,teleported:false};
  }
  function canDash(actor,time){return Boolean(actor?.dash)&&Number.isFinite(time)&&time-(actor.dashLast??-100)>=DASH_COOLDOWN;}
  function oldestRemoteBomb(bombs,owner){return bombs.filter(b=>b.owner===owner&&b.age>=REMOTE_MIN_AGE).sort((a,b)=>b.age-a.age||a.id-b.id)[0]||null;}
  return {DASH_COOLDOWN,REMOTE_MIN_AGE,PORTAL_COOLDOWN,dashPath,portalAt,portalDestination,slideBombStep,canDash,oldestRemoteBomb};
});

;

/* --- storm-collapse.js --- */
/* Colapso da arena: caixas pesadas descem em sequência. A colisão só ocorre ao pousar. */
(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaCollapse=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(){
  'use strict';
  const FALL=.50, STEP=.048;
  const MODES=Object.freeze(['blocks','meteors','lava']);
  const LABELS=Object.freeze({blocks:'Blocos em queda',meteors:'Chuva de meteoros',lava:'Lava subindo'});
  const clamp=(v,min,max)=>Math.max(min,Math.min(max,Number.isFinite(v)?v:min));
  const dims=w=>({cols:w.cols||w.tiles[0].length,rows:w.rows||w.tiles.length});
  const mode=w=>MODES.includes(w?.stormMode)?w.stormMode:'blocks';
  function pickMode(random=Math.random){return MODES[Math.floor(clamp(Number(random()),0,.999999)*MODES.length)];}
  function initialize(w,random=Math.random){
    w.stormRing=0;w.stormDrops=[];w.nextStormDrop=0;w.overtime=0;
    w.stormMode=pickMode(random);
    w.stormAxis=Math.floor(clamp(Number(random()),0,.999999)*2); // 0: colunas; 1: linhas
    w.stormSeed=Math.floor(clamp(Number(random()),0,.999999)*2147483647);
    return w.stormMode;
  }
  function maxRing(w){
    const {cols,rows}=dims(w);
    return mode(w)==='lava'?rows-2:mode(w)==='meteors'?Math.ceil((Math.min(cols,rows)-2)/2):w.stormAxis===1?Math.ceil((rows-2)/2):Math.ceil((cols-2)/2);
  }
  function perimeter(w,r){
    const {cols,rows}=dims(w),cells=[];
    if(!Number.isInteger(r)||r<1)return cells;
    if(mode(w)==='lava'){
      // Uma frente contínua de lava sobe do sul para o norte; nunca é instantânea.
      const y=rows-r-1;
      if(y<1)return cells;
      for(let x=1;x<cols-1;x++)cells.push({x,y,side:'bottom'});
      return cells;
    }
    if(mode(w)==='meteors'){
      // Meteoros fecham o perímetro externo em ordem embaralhada por partida.
      const left=r,right=cols-r-1,top=r,bottom=rows-r-1;
      if(left>right||top>bottom)return cells;
      for(let x=left;x<=right;x++){
        cells.push({x,y:top,side:'top'});
        if(bottom!==top)cells.push({x,y:bottom,side:'bottom'});
      }
      for(let y=top+1;y<bottom;y++){
        cells.push({x:left,y,side:'left'});
        if(right!==left)cells.push({x:right,y,side:'right'});
      }
      const seed=Number(w.stormSeed)||0;
      const hash=c=>{let n=(Math.imul(c.x+313,73856093)^Math.imul(c.y+137,19349663)^Math.imul(r+seed,83492791))>>>0;n=Math.imul(n^(n>>>16),2246822519)>>>0;return n;};
      cells.sort((a,b)=>hash(a)-hash(b)||a.y-b.y||a.x-b.x);
      return cells;
    }
    if(w.stormAxis===1){
      // Uma das variações da chuva de blocos: fecha do topo e do rodapé.
      const top=r,bottom=rows-r-1;
      if(top>bottom||bottom>=rows-1)return cells;
      for(let x=1;x<cols-1;x++){
        cells.push({x,y:top,side:'top'});
        if(bottom!==top)cells.push({x,y:bottom,side:'bottom'});
      }
      if((Number(w.stormSeed)||0)%2===1)cells.reverse();
      return cells;
    }
    // Compatibilidade com arenas anteriores: sem stormMode o padrão é lateral.
    const left=r,right=cols-r-1;
    if(left>right||right>=cols-1)return cells;
    for(let y=1;y<rows-1;y++){
      cells.push({x:left,y,side:'left'});
      if(right!==left)cells.push({x:right,y,side:'right'});
    }
    if(mode(w)==='blocks'&&(Number(w.stormSeed)||0)%2===1)cells.reverse();
    return cells;
  }
  function target(w){
    if(w.remaining>=95)return 0;
    const progress=(95-w.remaining)/12+(w.remaining<=0?w.overtime/5:0);
    return Math.min(maxRing(w),Math.max(0,Math.floor(progress)+1));
  }
  function step(w,dt,onCrush,onImpact){
    if(w.remaining<=0)w.overtime=(w.overtime||0)+dt;
    const targetRing=target(w),kind=mode(w);let started=0;
    while(w.stormRing<targetRing){
      const ring=++w.stormRing,begin=Math.max(w.time,w.nextStormDrop||0);
      const cells=perimeter(w,ring),interval=kind==='lava'?.012:kind==='meteors'?.060:STEP;
      const windup=kind==='lava'?1.08:kind==='meteors'?.78:FALL;
      for(const [i,c] of cells.entries())w.stormDrops.push({x:c.x,y:c.y,side:c.side,kind,ring,at:begin+i*interval,land:begin+i*interval+windup});
      w.nextStormDrop=begin+cells.length*interval+windup+.15;
      started++;
    }
    // Os avisos surgem antes dos impactos. Colisões só quando o perigo chega.
    for(const drop of w.stormDrops){
      if(drop.done||w.time<drop.land)continue;
      drop.done=true;
      const {x,y}=drop,position=`${x},${y}`;
      if(w.tiles[y]?.[x]===undefined)continue;
      w.tiles[y][x]=5;w.tilesRevision=(w.tilesRevision||0)+1;
      w.items?.delete(position);w.hiddenItems?.delete(position);
      if(w.bombs)w.bombs=w.bombs.filter(b=>b.x!==x||b.y!==y);
      if(w.flames)w.flames=w.flames.filter(f=>f.x!==x||f.y!==y);
      for(const p of w.characters||[])if(p.alive&&p.x===x&&p.y===y)onCrush(p,x,y);
      if(typeof onImpact==='function')onImpact(drop);
    }
    w.stormDrops=w.stormDrops.filter(d=>!d.done||w.time-d.land<.35);
    return started;
  }
  function visibleDrops(w){return (w.stormDrops||[]).filter(d=>w.time>=d.at-.13&&w.time<d.land+.3).map(d=>({x:d.x,y:d.y,side:d.side,kind:d.kind||mode(w),at:+d.at.toFixed(3),land:+d.land.toFixed(3)}));}
  function zoneContains(w,x,y,r){
    const {cols,rows}=dims(w);
    if(!Number.isFinite(r)||r<1)return false;
    if(mode(w)==='lava')return y>=rows-1-r;
    if(mode(w)==='meteors')return x<=r||x>=cols-1-r||y<=r||y>=rows-1-r;
    if(w.stormAxis===1)return y<=r||y>=rows-1-r;
    return x<=r||x>=cols-1-r;
  }
  function resolveWinner(characters,mode='ffa'){
    const list=[...(characters||[])];
    const ranking=(a,b)=>Number(b.alive)-Number(a.alive)||(b.score||0)-(a.score||0)||(b.kills||0)-(a.kills||0)||(b.eliminatedAt??-1)-(a.eliminatedAt??-1)||(b.tiePriority||0)-(a.tiePriority||0)||(a.id??0)-(b.id??0);
    if(mode==='ffa')return {winner:[...list].sort(ranking)[0]||null,winnerTeam:null};
    const teamResults=[0,1].map(team=>{
      const players=list.filter(p=>p.team===team);
      return {team,live:players.filter(p=>p.alive).length,score:players.reduce((n,p)=>n+(p.score||0),0),kills:players.reduce((n,p)=>n+(p.kills||0),0),survival:players.reduce((n,p)=>n+(p.eliminatedAt??0),0),priority:players.reduce((n,p)=>n+(p.tiePriority||0),0)};
    });
    teamResults.sort((a,b)=>b.live-a.live||b.score-a.score||b.kills-a.kills||b.survival-a.survival||b.priority-a.priority||a.team-b.team);
    return {winner:null,winnerTeam:teamResults[0]?.team??0};
  }
  return {MODES,LABELS,pickMode,initialize,step,target,maxRing,visibleDrops,zoneContains,resolveWinner,perimeter,FALL,STEP};
});

;

/* --- chaos-extreme.js --- */
/* VYRON 5.0.0 — eventos de Caos Extremo justos e com consequências distintas.
 * Mesma lógica de duração/contato no solo e no servidor multiplayer.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaChaosExtreme=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const MAX_PLAYERS=12;
 const KINDS=Object.freeze(['meteor','lava','surge']);
 const EVENTS=Object.freeze({
   meteor:Object.freeze({warning:1.8,active:0.95,effect:'impact',label:'☄️ METEOROS'}),
   lava:Object.freeze({warning:2.0,active:3.6,effect:'impact',label:'🌋 LAVA'}),
   surge:Object.freeze({warning:1.7,active:2.5,effect:'slow',slowSeconds:2.6,label:'⚡ ENERGIA'})
 });
 const enabled=(map,size,mode,selected)=>map==='chaos'&&size==='chaos'&&mode==='ffa'&&selected===true;
 const nextKind=wave=>KINDS[(Math.max(1,Math.floor(Number(wave)||1))-1)%KINDS.length];
 function applyPlayer(c){
   if(!c)return c;
   c.limit=Math.max(3,c.limit||1);c.range=Math.max(3,c.range||2);
   return c;
 }
 function init(w,on){
   w.chaosExtreme=!!on;w.chaosHazards=[];w.chaosWave=0;w.nextChaosWave=12;
   w.chaosContacts=new Set();
   return w;
 }
 function resolve(p,kind,time,onDamage=()=>{}){
   if(!p||!p.alive)return false;
   const spec=EVENTS[kind]||EVENTS.meteor;
   if(spec.effect==='slow'){
     p.shockUntil=Math.max(Number(p.shockUntil)||0,time+spec.slowSeconds);
     return 'slow';
   }
   onDamage(p,kind);return 'impact';
 }
 // Um evento atinge apenas na ENTRADA da casa ativa. Se o personagem sair e
 // voltar, pode sofrer um segundo impacto. Evita perder 3 escudos no mesmo ponto.
 function step(w,onContact,random=Math.random,onWave=()=>{}){
   if(!w?.chaosExtreme)return 0;
   const time=Number(w.time)||0;
   w.chaosHazards=(w.chaosHazards||[]).filter(h=>h.end>time);
   let spawned=0;
   if(time>=(w.nextChaosWave||12)){
     const wave=++w.chaosWave,kind=nextKind(wave),spec=EVENTS[kind];
     const amount=Math.min(8,5+Math.floor(wave/3));
     const occupied=new Set(w.chaosHazards.map(h=>`${h.x},${h.y}`));
     const cells=[],rows=w.tiles.length,cols=w.tiles[0].length;
     for(let tries=0;tries<amount*45&&cells.length<amount;tries++){
       const x=1+Math.floor(random()*(cols-2)),y=1+Math.floor(random()*(rows-2));
       const key=`${x},${y}`;
       if(w.tiles[y]?.[x]!==0||occupied.has(key)||
          w.characters.some(c=>c.alive&&Math.abs(c.x-x)+Math.abs(c.y-y)<(time<20?3:2)))continue;
       const exits=[[1,0],[-1,0],[0,1],[0,-1]].filter(([dx,dy])=>w.tiles[y+dy]?.[x+dx]===0).length;
       if(exits<2)continue; // Sem armadilhas inevitáveis em becos sem saída.
       occupied.add(key);
       cells.push({id:`${wave}-${x}-${y}`,x,y,kind,at:time,impact:time+spec.warning,end:time+spec.warning+spec.active});
     }
     w.chaosHazards.push(...cells);spawned=cells.length;
     w.nextChaosWave=time+Math.max(7,12-Math.floor(wave/3));
     if(spawned)onWave(kind,wave,spawned);
   }
   const previous=w.chaosContacts||new Set(),current=new Set();
   for(let i=0;i<w.characters.length;i++){
     const p=w.characters[i];if(!p.alive)continue;
     const h=w.chaosHazards.find(h=>h.x===p.x&&h.y===p.y&&time>=h.impact&&time<h.end);
     if(!h)continue;
     const contact=`${p.netId??p.id??i}|${h.id??`${h.at}-${h.x}-${h.y}`}`;
     current.add(contact);
     if(!previous.has(contact))onContact(p,h.kind);
   }
   w.chaosContacts=current;
   return spawned;
 }
 return {MAX_PLAYERS,KINDS,EVENTS,enabled,applyPlayer,init,resolve,nextKind,step};
});

;

/* --- arena-objectives.js --- */
/* VYRON 5.1.0 — Núcleos de domínio: lógica compartilhada e autoritativa.
 * Um único núcleo por vez; contestação bloqueia a captura; sem compra/vantagem P2W.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaObjectives=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const POINTS=90, HOLD_SECONDS=1.85, LIFE_SECONDS=22, FIRST_AT=9;
 const ROLES=Object.freeze(['hunter','sentinel','scout','tactician']);
 const ROLE_LABELS=Object.freeze({hunter:'Caçador',sentinel:'Sentinela',scout:'Explorador',tactician:'Estrategista'});
 const ROLE_EMOJI=Object.freeze({hunter:'🔥',sentinel:'🛡️',scout:'🧭',tactician:'🎯'});
 const key=(x,y)=>x+','+y;
 const distance=(a,b)=>Math.abs(a.x-b.x)+Math.abs(a.y-b.y);
 const directions=[[1,0],[-1,0],[0,1],[0,-1]];
 const roleFor=slot=>ROLES[Math.abs(Math.trunc(Number(slot)||0))%ROLES.length];
 function init(world,on){
  world.objectivesEnabled=!!on;world.objective=null;world.objectiveNextAt=FIRST_AT;
  world.objectiveIndex=0;world.objectiveLastCapture=null;world.objectiveLastStep=0;
  return world;
 }
 function candidates(w,site){
  const cols=w.tiles?.[0]?.length||0,rows=w.tiles?.length||0;
  if(cols<9||rows<9)return [];
  const targets=[{x:Math.round(cols*.25),y:Math.round(rows*.40)},{x:Math.floor(cols/2),y:Math.floor(rows/2)},{x:Math.round(cols*.75),y:Math.round(rows*.60)}];
  const focus=targets[site%3];const out=[];
  const blockedHazards=new Set((w.chaosHazards||[]).filter(h=>h.end>w.time).map(h=>key(h.x,h.y)));
  const occupiedPortals=new Set((w.portals||[]).map(p=>key(p.x,p.y)));
  for(let y=2;y<rows-2;y++)for(let x=2;x<cols-2;x++){
   if(w.tiles[y][x]!==0||blockedHazards.has(key(x,y))||occupiedPortals.has(key(x,y)))continue;
   if((w.characters||[]).some(p=>p.alive&&distance(p,{x,y})<4))continue;
   const exits=directions.filter(([dx,dy])=>w.tiles[y+dy]?.[x+dx]===0).length;
   if(exits<2)continue;
   out.push({x,y,score:distance(focus,{x,y})*10+(exits===2?2:0)});
  }
  return out.sort((a,b)=>a.score-b.score||a.y-b.y||a.x-b.x);
 }
 function step(w,dt,onCapture=()=>{}){
  if(!w?.objectivesEnabled)return null;
  const now=Number(w.time)||0;
  const elapsed=Math.max(0,Math.min(.15,now-(w.objectiveLastStep||0)));
  w.objectiveLastStep=now;
  if(w.objective&&now>=w.objective.expires){w.objective=null;w.objectiveNextAt=now+5;}
  if(!w.objective&&now>=w.objectiveNextAt){
   const possible=candidates(w,w.objectiveIndex||0);
   if(possible.length){const place=possible[0],n=(w.objectiveIndex||0)+1;
    w.objective={id:n,x:place.x,y:place.y,expires:now+LIFE_SECONDS,progress:0,holder:null,contested:false};
    w.objectiveIndex=n;
   }else w.objectiveNextAt=now+3;
  }
  const o=w.objective;
  if(!o)return null;
  const standing=(w.characters||[]).filter(p=>p.alive&&p.x===o.x&&p.y===o.y);
  const safe=!((w.chaosHazards||[]).some(h=>h.x===o.x&&h.y===o.y&&h.impact<=now&&h.end>now));
  // Colisão impede dois personagens na mesma casa. Um rival ao lado também disputa o núcleo.
  o.contested=standing.length>1||(standing.length===1&&(w.characters||[]).some(p=>p.alive&&p!==standing[0]&&distance(p,o)<=1));
  if(standing.length!==1||!safe||o.contested){
   if(!standing.length){o.progress=Math.max(0,o.progress-elapsed*.55);if(o.progress===0)o.holder=null;}
   return null;
  }
  const p=standing[0],id=String(p.netId??p.id??p.name);
  if(o.holder!==id){o.holder=id;o.progress=0;}
  o.progress=Math.min(HOLD_SECONDS,o.progress+elapsed);
  if(o.progress+1e-8<HOLD_SECONDS)return null;
  const reward={id:o.id,x:o.x,y:o.y,playerId:id,name:p.name||'Jogador',points:POINTS,time:now};
  p.score=(Number(p.score)||0)+POINTS;
  p.objectivesCaptured=(p.objectivesCaptured||0)+1;
  w.objectiveLastCapture=reward;w.objective=null;w.objectiveNextAt=now+10;
  onCapture(p,reward);
  return reward;
 }
 function objectivePreference(bot,w){
  if(!w?.objectivesEnabled||!w.objective||!bot?.alive)return false;
  const d=distance(bot,w.objective),remaining=w.objective.expires-w.time;
  if(remaining<Math.max(3,d*(Number(bot.step)||.23)*1.25))return false;
  const role=bot.aiRole||'scout';
  return (role==='sentinel'&&d<=18)||(role==='tactician'&&d<=12)||(role==='scout'&&d<=7);
 }
 // Busca de caminho limitada. Usada por bots somente quando o objetivo é público.
 function routeStep(w,actor,{blocked=()=>false,danger=()=>0,maxNodes=420}={}){
  const objective=w?.objective;
  if(!objective||!actor)return null;
  if(actor.x===objective.x&&actor.y===objective.y)return {arrived:true,dir:null};
  const queue=[{x:actor.x,y:actor.y,dir:null}],seen=new Set([key(actor.x,actor.y)]);
  for(let i=0;i<queue.length&&i<maxNodes;i++){
   const current=queue[i];
   for(const [dx,dy] of directions){
    const x=current.x+dx,y=current.y+dy,id=key(x,y);
    if(seen.has(id)||w.tiles[y]?.[x]!==0||blocked(x,y)||Number(danger(x,y))>=10)continue;
    const first=current.dir||[dx,dy];
    if(x===objective.x&&y===objective.y)return {arrived:false,dir:first};
    seen.add(id);queue.push({x,y,dir:first});
   }
  }
  return null;
 }
 function flankChance(level,role){
  const base=level==='hard'?.72:level==='normal'?.44:.10;
  return Math.min(.90,base*({hunter:.92,sentinel:.54,scout:.60,tactician:1.42}[role]||1));
 }
 function attackRoll(random,role){
  const modifier={hunter:.76,sentinel:1.34,scout:1.23,tactician:.95}[role]||1;
  return Math.min(1,Math.max(0,random()*modifier));
 }
 return {POINTS,HOLD_SECONDS,LIFE_SECONDS,FIRST_AT,ROLES,ROLE_LABELS,ROLE_EMOJI,roleFor,init,step,candidates,objectivePreference,routeStep,flankChance,attackRoll};
});

;

/* --- bot-ai.js --- */
/* VYRON 2.3.8: objetivo persistente para evitar oscilações entre quadrados.
 * Planejamento compartilhado com os testes Node.js, sem dependências extras.
 */
(function(root,factory){
  const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaBotAI=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const DIRS=[[1,0],[-1,0],[0,1],[0,-1]];
  const key=(x,y)=>x+','+y;
  function validCrate(tiles,x,y){return tiles[y]?.[x]===2||tiles[y]?.[x]===3;}
  function adjacentCrate(tiles,x,y){
    for(const [dx,dy] of DIRS)if(validCrate(tiles,x+dx,y+dy))return {x:x+dx,y:y+dy};
    return null;
  }
  function same(a,b){return !!a&&!!b&&a.x===b.x&&a.y===b.y;}
  function nextMove({tiles,items=new Map(),characters=[],character,difficulty='normal',blocked,danger,random=Math.random,plan=null,avoidCrateAt=null,tactics=null}){
    if(!tiles?.length||!character)return null;
    const h=tiles.length,w=tiles[0].length;
    const sx=character.x,sy=character.y;
    const prev=plan||character.aiPlan||null;
    const maxDepth=difficulty==='easy'?15:difficulty==='normal'?29:45;
    const maxNodes=difficulty==='easy'?180:difficulty==='normal'?460:850;
    const seen=new Set([key(sx,sy)]);
    const nodes=[{x:sx,y:sy,depth:0,first:null}];
    // Ordem estável de vizinhos (sem sort aleatório a cada decisão): não muda de
    // direção à toa quando há duas rotas de mesmo comprimento.
    const previousDir=prev?.dir;
    const dirs=previousDir?[previousDir,...DIRS.filter(d=>d!==previousDir&&(d[0]!==previousDir[0]||d[1]!==previousDir[1]))]:DIRS;
    for(let head=0;head<nodes.length&&head<maxNodes;head++){
      const p=nodes[head];
      if(p.depth>=maxDepth)continue;
      for(const dir of dirs){
        const nx=p.x+dir[0],ny=p.y+dir[1],k=key(nx,ny);
        if(nx<1||ny<1||nx>=w-1||ny>=h-1||seen.has(k)||blocked(nx,ny)||danger(nx,ny)>=10)continue;
        seen.add(k);nodes.push({x:nx,y:ny,depth:p.depth+1,first:p.first||dir});
      }
    }
    const history=Array.isArray(prev?.history)?prev.history:[];
    const best={items:null,crates:null,enemies:null,explore:null};
    const attackRange=Math.max(2,Math.min(6,Number(character.range)||2));
    const lineClear=(from,to)=>{
      const dist=Math.abs(from.x-to.x)+Math.abs(from.y-to.y);
      if(dist<1||dist>attackRange||from.x!==to.x&&from.y!==to.y)return false;
      const dx=Math.sign(to.x-from.x),dy=Math.sign(to.y-from.y);
      for(let k=1;k<dist;k++)if(tiles[from.y+k*dy]?.[from.x+k*dx]!==0)return false;
      return true;
    };
    function consider(group,node,score,goal,target,object=null,action=null){
      const k=key(node.x,node.y);
      if(prev?.goal===goal&&same(prev.target,target)&&(object==null||same(prev.object,object)))score+=42;
      if(node.first&&previousDir&&node.first[0]===-previousDir[0]&&node.first[1]===-previousDir[1])score-=5;
      if(history.includes(k))score-=Math.min(8,2*history.filter(x=>x===k).length);
      if(!best[group]||score>best[group].score)best[group]={score,node,goal,target,object,action};
    }
    const rivals=characters.filter(c=>c.alive!==false&&c.id!==character.id);
    for(const p of nodes){
      const hazard=danger(p.x,p.y);
      if(hazard>=10)continue;
      const at={x:p.x,y:p.y};
      const item=items.get(key(p.x,p.y));
      if(item&&!String(item).startsWith('skull')&&p.depth>0){
        const bonus=(item==='speed'&&!(character.speedBoost>0)?18:0)+(item==='shield'&&!character.shield?14:0);
        consider('items',p,205+bonus-p.depth*3-hazard*2,'coletar poder',at);
      }
      let crate=adjacentCrate(tiles,p.x,p.y);
      if(crate&&!(avoidCrateAt&&p.x===avoidCrateAt.x&&p.y===avoidCrateAt.y)){
        const amount=DIRS.reduce((sum,[dx,dy])=>sum+(validCrate(tiles,p.x+dx,p.y+dy)?1:0),0);
        // Quando já está ao lado da caixa, a ação correta é colocar bomba,
        // não andar para o quadrado vizinho e depois voltar.
        consider('crates',p,112+amount*6-p.depth*2.1-hazard*2,'abrir caixas',at,crate,p.depth===0?'bomb':null);
      }
      if(rivals.length){
        const enemyDistance=Math.min(...rivals.map(c=>Math.abs(c.x-p.x)+Math.abs(c.y-p.y)));
        const aligned=rivals.some(c=>lineClear(at,c));
        // Primeiro encontra uma casa de ataque com linha de explosão livre;
        // depois busca um corredor de flanqueamento sem pisar no rival.
        if(enemyDistance>0&&(aligned||enemyDistance<=5)){
          const score=(aligned?114:83)-p.depth*2.3-enemyDistance*2-hazard*3;
          consider('enemies',p,score,'pressionar rival',at,null,p.depth===0&&aligned?'bomb':null);
        }
      }
      if(p.depth>=3){
        const novelty=history.includes(key(p.x,p.y))?-15:0;
        const distanceToRival=rivals.length?Math.min(...rivals.map(c=>Math.abs(c.x-p.x)+Math.abs(c.y-p.y))):10;
        const score=14+Math.min(p.depth,12)*1.15-distanceToRival*.28+novelty-hazard*3;
        consider('explore',p,score,'explorar',at);
      }
    }
    // Reutiliza o objetivo quando ele ainda existe. A prioridade dos itens
    // continua maior, mas sem alternar entre duas caixas a cada passo.
    let choice=best.items||best.crates||best.enemies||best.explore;
    if(tactics){
      // Comparação de utilidade (benefício esperado / custo + risco): itens,
      // abrir caixas, pressão sobre rival e exploração concorrem entre si.
      const strategyWeights={
        cautious:{items:1.20,crates:1.13,enemies:.62,explore:1.06},
        balanced:{items:1.12,crates:1.02,enemies:1.15,explore:.86},
        pressure:{items:1.03,crates:.92,enemies:1.65,explore:.75}
      }[tactics.stance]||{items:1.12,crates:1.08,enemies:.8,explore:1};
      const baselines={items:205,crates:112,enemies:72,explore:25};
      const options=Object.entries(best).filter(([,candidate])=>candidate);
      options.sort((a,b)=>b[1].score/baselines[b[0]]*strategyWeights[b[0]]-
        a[1].score/baselines[a[0]]*strategyWeights[a[0]]);
      choice=options[0]?.[1]||choice;
    }
    if(!choice)return null;
    if(!tactics&&best.crates&&choice.goal==='coletar poder'&&prev?.goal==='abrir caixas'&&same(best.crates.target,prev.target)&&best.crates.score>choice.score-65)choice=best.crates;
    if(choice.action==='bomb'){
      return {dir:null,action:'bomb',goal:choice.goal,score:choice.score,target:choice.target,object:choice.object};
    }
    if(!choice.node.first)return {dir:null,action:'wait',goal:choice.goal,score:choice.score,target:choice.target,object:choice.object};
    return {dir:choice.node.first,action:'move',goal:choice.goal,score:choice.score,target:choice.target,object:choice.object};
  }
  function advancePlan(previous,result,x,y){
    const history=(previous?.history||[]).slice(-13);
    history.push(key(x,y));
    return {goal:result?.goal||'explorar',target:result?.target||null,object:result?.object||null,
      dir:result?.dir||previous?.dir||null,history};
  }
  return {nextMove,advancePlan};
});

;

/* --- arena-visuals.js --- */
/* VYRON Boom Arena 2.2.9 — pure visual forecasting and deterministic ambience. */
(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaVisuals=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const DIRS=[[1,0],[-1,0],[0,1],[0,-1]];
  const BLAST=typeof module==='object'&&module.exports?require('./blast-rules'):(typeof globalThis!=='undefined'?globalThis.BoomArenaBlastRules:null);
  function hash(x,y,seed=1){
    let n=(Math.imul(x+587,374761393)^Math.imul(y+71,668265263)^Math.imul(seed+17,2246822519))>>>0;
    n=Math.imul(n^(n>>>13),1274126177)>>>0;
    return ((n^(n>>>16))>>>0)/4294967295;
  }
  // Warning tiles are visual only. Blast blockers match the server rules (1,4 solid; 2,3 breakable).
  function forecastBombs(tiles,bombs,threshold=1.05,now=0){
    const result=new Map();
    if(!Array.isArray(tiles)||!tiles.length||!Array.isArray(bombs))return result;
    const height=tiles.length,width=tiles[0].length;
    const mark=(x,y,secs)=>{
      const key=x+','+y,old=result.get(key);
      if(old===undefined||secs<old)result.set(key,secs);
    };
    const chain=BLAST?.chainTimes(tiles,bombs,now)||[];
    for(let i=0;i<bombs.length;i++){
      const bomb=bombs[i];
      if(!bomb||!Number.isInteger(bomb.x)||!Number.isInteger(bomb.y)||!Number.isFinite(bomb.fuse)||!Number.isFinite(bomb.age))continue;
      if(bomb.x<0||bomb.x>=width||bomb.y<0||bomb.y>=height)continue;
      const secs=Number.isFinite(chain[i])?chain[i]:Math.max(0,bomb.fuse-bomb.age)+Math.max(0,(bomb.frozenUntil||0)-now);
      if(secs>threshold)continue;
      mark(bomb.x,bomb.y,secs);
      const range=Math.min(12,Math.max(0,Math.floor(bomb.range)||0));
      for(const [dx,dy] of DIRS){
        for(let k=1;k<=range;k++){
          const x=bomb.x+dx*k,y=bomb.y+dy*k;
          if(x<0||y<0||x>=width||y>=height)break;
          const type=tiles[y]?.[x];
          if(type===1||type===4||type===5)break;
          mark(x,y,secs);
          if(type===2||type===3)break;
        }
      }
    }
    return result;
  }
  function dangerNear(tiles,bombs,player,flames=[],threshold=1.05,cachedThreats=null){
    if(!player||!player.alive)return {level:0,time:null};
    if(flames.some(f=>f.x===player.x&&f.y===player.y))return {level:3,time:0};
    const threats=cachedThreats||forecastBombs(tiles,bombs,threshold),v=threats.get(player.x+','+player.y);
    if(v!==undefined)return {level:v<=.60?3:2,time:v};
    const nearest=DIRS.map(([dx,dy])=>threats.get((player.x+dx)+','+(player.y+dy))).filter(v=>v!==undefined);
    return nearest.length?{level:1,time:Math.min(...nearest)}:{level:0,time:null};
  }
  function ambientPoints(map,x0,y0,x1,y1,time,low=false){
    const seeds={forest:19,desert:29,frost:39,volcano:49,ruins:59,neon:69,amazonia:79,caatinga:89,cerrado:99,pantanal:109,mataatlantica:119,pampas:129,chaos:139};
    const out=[],step=low?8:4,seed=seeds[map]||19;
    for(let y=Math.max(0,y0);y<=y1;y++)for(let x=Math.max(0,x0);x<=x1;x++){
      if((x+Math.imul(y,7))%step!==0||hash(x,y,seed)<.45)continue;
      const a=hash(x,y,seed+1),b=hash(x,y,seed+2),phase=time*(map==='desert'?.29:.38)+a*6.283;
      out.push({x:x+.13+a*.65+Math.sin(phase)*.10,y:y+.12+b*.62+Math.cos(phase*.81)*.10,alpha:.12+.17*(.5+.5*Math.sin(phase)),size:map==='frost'||map==='pantanal'?1.6:map==='desert'||map==='caatinga'?2.2:map==='neon'?1.7:map==='chaos'?2.8:2.5});
    }
    return out;
  }
  return {hash,forecastBombs,dangerNear,ambientPoints};
});

;

/* --- player-motion.js --- */
/* VYRON Boom Arena Alpha 2.3.3 — ajustes do personagem; somente apresentação e entradas. */
(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaPlayerMotion=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(){
  'use strict';
  const VECTORS=Object.freeze({up:[0,-1],down:[0,1],left:[-1,0],right:[1,0]});
  const DIRECTIONS=Object.keys(VECTORS);
  function pickDirection(preferences,canTravel,assist=true){
    const dirs=[...new Set((preferences||[]).filter(d=>DIRECTIONS.includes(d)))];
    if(!dirs.length)return null;
    if(!assist||typeof canTravel!=='function')return dirs[0];
    return dirs.find(d=>canTravel(d))||dirs[0];
  }
  function normalizeStep(step){return Number.isFinite(step)?Math.max(.09,Math.min(.5,step)):.185;}
  function motion(t,actor={},moving=false,quality='auto',reduced=false){
    const time=Number.isFinite(t)?t:0;
    const speed=normalizeStep(actor.step);
    const id=Number.isFinite(actor.id)?actor.id:0;
    const period=speed*1.16;
    const phase=(time/period+id*.19)*Math.PI*2;
    const action=!(reduced||quality==='low');
    const species=['hamster','rabbit','fox','cat'].includes(actor.animal)?actor.animal:'hamster';
    const gait={hamster:1.12,rabbit:1.48,fox:.88,cat:.65}[species];
    const intensity=moving?1:.12;
    const frame=moving?1+Math.floor(((time/period+id*.19)%1+1)%1*3):(Math.floor(time*1.8+id)%11===0?2:0);
    const stepWave=Math.abs(Math.sin(phase));
    const bob=action?(moving?-2.1*gait*stepWave:-.65*Math.sin(time*2.8+id)):0;
    const tilt=action&&moving?Math.sin(phase)*.047*(species==='fox'?1.45:species==='cat'?.55:1):0;
    const stretch=action&&moving?.035*Math.sin(phase)*(species==='rabbit'?.65:1):0;
    const squash=action&&moving?Math.max(0,Math.sin(phase))*.055*(species==='hamster'?1.35:1):0;
    return {frame, bob, tilt, scaleX:1+stretch,scaleY:1-squash,stepWave:intensity*stepWave,trail:action&&moving};
  }
  const smoothstep=v=>{const t=Math.max(0,Math.min(1,Number.isFinite(v)?v:0));return t*t*(3-2*t);};
  // All action transforms are visuals only: no movement, collision or cooldown changes.
  function actionMotion(pose,animal='hamster',reduced=false,quality='auto'){
    if(!pose||reduced||quality==='low')return {bounce:0,tilt:0,scale:1,opacity:pose?.kind==='eliminate'?Math.max(0,1-smoothstep(pose.progress)):1};
    const progress=smoothstep(pose.progress),wave=Math.sin(Math.PI*progress),time=Number.isFinite(pose.age)?pose.age:0;
    const species=['hamster','rabbit','fox','cat'].includes(animal)?animal:'hamster';
    const unique={hamster:{jump:.85,roll:1.1},rabbit:{jump:1.5,roll:.75},fox:{jump:1.1,roll:1.3},cat:{jump:1.05,roll:.65}}[species];
    let bounce=0,tilt=0,scale=1,opacity=1;
    switch(pose.kind){
      case 'plant':bounce=-7*wave*unique.jump;tilt=.17*wave*unique.roll;scale=1-.045*wave;break;
      case 'pickup':bounce=-11*wave*unique.jump;scale=1+.15*wave;break;
      case 'victory':bounce=-Math.abs(Math.sin(time*11))*11*unique.jump;tilt=Math.sin(time*10)*.12*unique.roll;scale=1+.06*Math.abs(Math.sin(time*9));break;
      case 'dash':bounce=-5*wave*unique.jump;tilt=.23*wave*unique.roll;scale=1+.17*wave;break;
      case 'remote':tilt=-.12*wave*unique.roll;scale=1+.07*wave;break;
      case 'portal':bounce=-13*wave*unique.jump;scale=1-.31*wave;break;
      case 'eliminate':bounce=-34*progress;tilt=.35*progress*unique.roll;opacity=1-progress;break;
      case 'shield':bounce=-3*wave;scale=1+.08*wave;break;
    }
    return {bounce,tilt,scale,opacity};
  }
  function powers(c){
    if(!c)return {range:2,bombs:1,speed:'Normal',shields:0,abilities:[]};
    const step=normalizeStep(c.step);
    const speed=step<=.115?'Muito rápido':step<=.155?'Rápido':'Normal';
    const abilities=[c.kick?'Deslizar':'',c.dash?'Impulso':'',c.remote?'Detonar':''].filter(Boolean);
    return {range:Math.max(1,c.range||2),bombs:Math.max(1,c.limit||1),speed,shields:Math.max(0,c.shield||0),abilities};
  }
  return {VECTORS,pickDirection,motion,actionMotion,powers};
});

;

/* --- player-art.js --- */
/* Alpha 2.3.4 — lightweight character cosmetics; visual-only, no collisions or buffs. */
(function(root,factory){
 const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
 if(root)root.BoomArenaPlayerArt=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const SPECIES=Object.freeze(['hamster','rabbit','fox','cat']);
 const ACCESSORIES=Object.freeze(['none','scarf','goggles','flower','cap','bandana','headphones','crown','pirate','halo','wings','storm-visor','magma-helm','void-crown']);
 const TRAILS=Object.freeze(['normal','stars','bubbles','sparks','leaves','chaos-sparks','chaos-flame','chaos-runes']);
 const POSES=Object.freeze(['plant','pickup','victory','eliminate','dash','remote','portal','shield']);
 const validAccessory=v=>ACCESSORIES.includes(v)?v:'none';
 const validTrail=v=>TRAILS.includes(v)?v:'normal';
 function trail(ctx,{x=0,y=0,facing='down',time=0,stepWave=0,style='normal',animal='hamster',quality='auto',reduced=false}={}){
   if(reduced||quality==='low'||!Number.isFinite(x)||!Number.isFinite(y))return;
   const type=validTrail(style);
   const dir={down:[0,1],up:[0,-1],left:[-1,0],right:[1,0]}[facing]||[0,1];
   const fade=Math.max(.06,Math.min(.43,.10+stepWave*.25));
   ctx.save();ctx.globalAlpha=fade;ctx.lineCap='round';
   const colors={normal:'#d7ebec',stars:'#fff1a0',bubbles:'#96e8ff',sparks:'#ffc18a',leaves:'#a5f5bb','chaos-sparks':'#70cfff','chaos-flame':'#ff804d','chaos-runes':'#bd91ff'};ctx.fillStyle=colors[type];ctx.strokeStyle=colors[type];
   const ox=x-dir[0]*16,oy=y+14-dir[1]*11;
   for(let i=0;i<2;i++){
     const xx=ox+(i?6:-6)-(dir[0]*i*6),yy=oy+(i?3:0)-(dir[1]*i*6);
     if(type==='chaos-sparks'||type==='chaos-flame'||type==='chaos-runes'){
       ctx.beginPath();ctx.moveTo(xx,yy-5);ctx.lineTo(xx+4,yy);ctx.lineTo(xx,yy+5);ctx.lineTo(xx-4,yy);ctx.closePath();ctx.fill();
     }else if(type==='stars'){
       const r=i?3:4;ctx.beginPath();for(let k=0;k<10;k++){const a=k*Math.PI/5-Math.PI/2,rad=k%2?r*.43:r;const px=xx+Math.cos(a)*rad,py=yy+Math.sin(a)*rad;if(k)ctx.lineTo(px,py);else ctx.moveTo(px,py);}ctx.closePath();ctx.fill();
     }else if(type==='bubbles'){ctx.lineWidth=1.6;ctx.beginPath();ctx.arc(xx,yy,i?2.4:3.6,0,Math.PI*2);ctx.stroke();
     }else if(type==='sparks'){ctx.lineWidth=1.7;ctx.beginPath();ctx.moveTo(xx-3,yy+2);ctx.lineTo(xx+1,yy-2);ctx.lineTo(xx-1,yy+3);ctx.lineTo(xx+4,yy-1);ctx.stroke();
     }else if(type==='leaves'){ctx.beginPath();ctx.ellipse(xx,yy,i?2.3:3.8,i?1.7:2.5,time*.75+i,0,Math.PI*2);ctx.fill();
     }else{ctx.beginPath();ctx.ellipse(xx,yy,i?2.3:3.5,i?1.5:2,0,0,Math.PI*2);ctx.fill();}
   }ctx.restore();
 }
 function expression(time,animal,pose,moving,reduced=false,context=null){
   if(pose?.kind==='victory')return 'happy';
   if(pose?.kind==='eliminate')return 'dizzy';
   if(pose?.kind==='plant'||pose?.kind==='remote'||pose?.kind==='dash')return 'focused';
   if(pose?.kind==='pickup'||pose?.kind==='portal'||pose?.kind==='shield')return 'surprise';
   if(context==='danger'&&!reduced)return 'worried';
   if(reduced)return 'idle';
   const offset={hamster:0,rabbit:.8,fox:1.45,cat:2.1}[animal]||0;
   const blink=(time+offset)%4.3;
   return blink<.13?'blink':moving?'focused':'idle';
 }
 function spriteFrame(time,animal,baseFrame=0,pose=null,reduced=false){
   if(reduced||!pose)return baseFrame;
   // Animation frames are 0..3; distinct animal posing, within original directional layout.
   const idx={hamster:1,rabbit:2,fox:3,cat:1}[animal]||1;
   if(pose.kind==='plant')return idx;
   if(pose.kind==='victory')return 1+Math.floor((time*7)%3);
   if(pose.kind==='pickup'||pose.kind==='portal')return 2;
   if(pose.kind==='dash')return 3;
   return baseFrame;
 }
 function behind(ctx,animal,time,pose,quality='auto',reduced=false){
   if(reduced||quality==='low')return;
   const sw=Math.sin(time*7),wave=Math.sin(time*9);
   ctx.save();ctx.lineCap='round';
   if(animal==='fox'){
     // Responsive, painted tail silhouette just behind fox sprite.
     ctx.translate(14,4);ctx.rotate(.14*sw+(pose?.kind==='victory'?.3:0));
     ctx.fillStyle='#d77d48';ctx.beginPath();ctx.moveTo(1,6);ctx.bezierCurveTo(14,2,29,-10,25,-18);ctx.bezierCurveTo(40,-2,27,16,7,12);ctx.closePath();ctx.fill();
     ctx.fillStyle='#fff4df';ctx.beginPath();ctx.moveTo(25,-18);ctx.bezierCurveTo(34,-13,35,-6,29,1);ctx.lineTo(18,-3);ctx.closePath();ctx.fill();
   }else if(animal==='rabbit'){
     // Animated secondary ear tips for characteristic lively silhouette.
     ctx.strokeStyle='#f5b5c1';ctx.lineWidth=3;
     ctx.beginPath();ctx.moveTo(-12,-34);ctx.quadraticCurveTo(-13+wave*2,-45,-11+wave*2,-49);ctx.moveTo(12,-34);ctx.quadraticCurveTo(12-wave*2,-45,10-wave*2,-49);ctx.stroke();
   }else if(animal==='cat'){
     ctx.strokeStyle='#c09b86';ctx.lineWidth=5;ctx.beginPath();ctx.moveTo(12,8);ctx.bezierCurveTo(30,9,26,-7+wave*2,23,-9);ctx.stroke();
   }else if(animal==='hamster'){
     ctx.fillStyle='#f9c6aa66';ctx.beginPath();ctx.ellipse(-16,-9,3+Math.abs(sw),4,0,0,6.29);ctx.ellipse(16,-9,3+Math.abs(sw),4,0,0,6.29);ctx.fill();
   }
   ctx.restore();
 }
 function front(ctx,{animal='hamster',accessory='none',facing='down',time=0,pose=null,moving=false,emotion=null,reduced=false,quality='auto'}={}){
   const expr=expression(time,animal,pose,moving,reduced,emotion),acc=validAccessory(accessory);
   const back=facing==='up',side=facing==='left'||facing==='right';
   ctx.save();ctx.lineCap='round';ctx.lineJoin='round';
   if(!back&&!side){
     const y=-16;
     if(expr==='blink'||expr==='happy'){
       ctx.strokeStyle='#334054';ctx.lineWidth=1.8;
       ctx.beginPath();ctx.moveTo(-10,y);ctx.quadraticCurveTo(-7,y+(expr==='happy'?-2:2),-4,y);ctx.moveTo(4,y);ctx.quadraticCurveTo(7,y+(expr==='happy'?-2:2),10,y);ctx.stroke();
     }else if(expr==='dizzy'){
       ctx.strokeStyle='#566078';ctx.lineWidth=1.3;for(const x of [-7,7]){ctx.beginPath();ctx.moveTo(x-2,y-2);ctx.lineTo(x+2,y+2);ctx.moveTo(x+2,y-2);ctx.lineTo(x-2,y+2);ctx.stroke();}
     }else if(expr==='surprise'){
       ctx.fillStyle='#f6fdff';ctx.beginPath();ctx.ellipse(-7,y,3.5,4.3,0,0,6.283);ctx.ellipse(7,y,3.5,4.3,0,0,6.283);ctx.fill();
       ctx.fillStyle='#26374c';ctx.beginPath();ctx.ellipse(-7,y,1.6,2.8,0,0,6.283);ctx.ellipse(7,y,1.6,2.8,0,0,6.283);ctx.fill();
     }else if(expr==='worried'){
       ctx.strokeStyle='#42394d';ctx.lineWidth=1.8;
       ctx.beginPath();ctx.moveTo(-11,y-7);ctx.lineTo(-4,y-10);ctx.moveTo(11,y-7);ctx.lineTo(4,y-10);ctx.stroke();
       ctx.fillStyle='#34445c';ctx.beginPath();ctx.arc(-7,y,2.2,0,Math.PI*2);ctx.arc(7,y,2.2,0,Math.PI*2);ctx.fill();
       ctx.strokeStyle='#90526a';ctx.beginPath();ctx.arc(0,-5,2.4,0,Math.PI);ctx.stroke();
       if(!reduced){ctx.fillStyle='#91e8f8';ctx.beginPath();ctx.ellipse(17,-13,2.2,3.8,-.2,0,Math.PI*2);ctx.fill();}
     }else if(expr==='focused'){
       ctx.strokeStyle='#574d55';ctx.lineWidth=1.4;ctx.beginPath();ctx.moveTo(-11,y-8);ctx.lineTo(-4,y-6);ctx.moveTo(11,y-8);ctx.lineTo(4,y-6);ctx.stroke();
     }
     if(expr==='happy'){ctx.strokeStyle='#743b49';ctx.lineWidth=1.8;ctx.beginPath();ctx.arc(0,-6,4,.15,Math.PI-.15);ctx.stroke();}
     else if(expr==='surprise'){ctx.fillStyle='#7e4954';ctx.beginPath();ctx.ellipse(0,-6,2,3.5,0,0,6.283);ctx.fill();}
     if(!reduced&&quality!=='low'&&animal==='cat'){
       const w=Math.sin(time*5)*1.3;
       ctx.strokeStyle='#faf0dc';ctx.lineWidth=1.2;ctx.beginPath();ctx.moveTo(-3,-9);ctx.lineTo(-18+w,-11);ctx.moveTo(3,-9);ctx.lineTo(18+w,-11);ctx.stroke();
     }
   }
   if(acc==='scarf'){
     ctx.fillStyle='#ff678f';ctx.beginPath();ctx.ellipse(0,2,15,4,0,0,Math.PI*2);ctx.fill();
     ctx.fillStyle='#ffd2d8';ctx.fillRect(-11,-1,22,1.5);
     ctx.fillStyle='#e8407b';ctx.beginPath();ctx.moveTo(6,3);ctx.lineTo(16,3);ctx.lineTo(14,17);ctx.lineTo(8,15);ctx.closePath();ctx.fill();
   }else if(acc==='goggles'){
     ctx.strokeStyle='#ffdd86';ctx.lineWidth=3;ctx.beginPath();ctx.arc(-8,-17,6,0,Math.PI*2);ctx.arc(8,-17,6,0,Math.PI*2);ctx.moveTo(-2,-17);ctx.lineTo(2,-17);ctx.stroke();
     ctx.strokeStyle='#183c56';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(-8,-17,5,0,Math.PI*2);ctx.arc(8,-17,5,0,Math.PI*2);ctx.stroke();
   }else if(acc==='flower'){
     ctx.translate(13,-32);const shades=['#ff9cce','#fff0a4','#f9b5db','#ffa1ca','#ffcfed'];
     shades.forEach((col,i)=>{ctx.fillStyle=col;ctx.beginPath();ctx.ellipse(Math.cos(i*1.256)*5,Math.sin(i*1.256)*5,3.8,5,i*1.256,0,Math.PI*2);ctx.fill();});
     ctx.fillStyle='#ffc34a';ctx.beginPath();ctx.arc(0,0,3,0,Math.PI*2);ctx.fill();
   }else if(acc==='cap'){
     ctx.fillStyle='#6b8aff';ctx.beginPath();ctx.ellipse(0,-34,16,8,0,Math.PI,Math.PI*2);ctx.lineTo(16,-32);ctx.lineTo(-16,-32);ctx.fill();
     ctx.fillStyle='#3e5bd2';ctx.beginPath();ctx.ellipse(0,-31,19,4,0,0,Math.PI*2);ctx.fill();
   }
   // Premium accessories are decorative; silhouettes remain within the same collision tile.
   if(acc==='bandana'){
     ctx.fillStyle='#f67869';ctx.beginPath();ctx.ellipse(0,-28,17,4,0,0,6.283);ctx.fill();
     ctx.fillStyle='#ffb09c';ctx.beginPath();ctx.moveTo(-12,-26);ctx.lineTo(-19,-20);ctx.lineTo(-14,-17);ctx.closePath();ctx.fill();
   }else if(acc==='headphones'){
     ctx.strokeStyle='#44c6fc';ctx.lineWidth=5;ctx.beginPath();ctx.arc(0,-19,20,Math.PI,Math.PI*2);ctx.stroke();
     ctx.fillStyle='#163552';for(const x of [-19,19]){ctx.fillRect(x-4,-22,8,12);ctx.strokeStyle='#75eff9';ctx.lineWidth=1.5;ctx.strokeRect(x-4,-22,8,12);}
   }else if(acc==='crown'){
     ctx.fillStyle='#fbd371';ctx.strokeStyle='#8b5b2c';ctx.lineWidth=1.6;ctx.beginPath();ctx.moveTo(-15,-33);ctx.lineTo(-17,-45);ctx.lineTo(-8,-40);ctx.lineTo(0,-51);ctx.lineTo(8,-40);ctx.lineTo(17,-45);ctx.lineTo(15,-33);ctx.closePath();ctx.fill();ctx.stroke();
   }else if(acc==='pirate'){
     ctx.fillStyle='#1e2a42';ctx.beginPath();ctx.ellipse(0,-34,24,5,0,0,6.283);ctx.fill();ctx.beginPath();ctx.moveTo(-17,-34);ctx.lineTo(-14,-47);ctx.quadraticCurveTo(0,-42,14,-47);ctx.lineTo(17,-34);ctx.fill();
     ctx.fillStyle='#e5d8b2';ctx.font='bold 11px sans-serif';ctx.textAlign='center';ctx.fillText('★',0,-35);
   }else if(acc==='halo'){
     ctx.strokeStyle='#ffeaa3';ctx.lineWidth=4;ctx.beginPath();ctx.ellipse(0,-48,18,5,0,0,6.283);ctx.stroke();
   }else if(acc==='wings'){
     ctx.fillStyle='#d9f1ff';ctx.strokeStyle='#71b6eb';ctx.lineWidth=1.5;
     for(const sign of [-1,1]){ctx.save();ctx.scale(sign,1);ctx.beginPath();ctx.moveTo(13,-6);ctx.quadraticCurveTo(32,-29,25,-1);ctx.quadraticCurveTo(19,8,13,-6);ctx.fill();ctx.stroke();ctx.restore();}
   }
   if(acc==='storm-visor'){
     ctx.strokeStyle='#6bdfff';ctx.lineWidth=3;ctx.beginPath();ctx.moveTo(-16,-22);ctx.lineTo(-10,-29);ctx.lineTo(8,-29);ctx.lineTo(16,-24);ctx.stroke();
     ctx.fillStyle='#65d9ff';ctx.fillRect(-9,-26,18,4);
   }else if(acc==='magma-helm'){
     ctx.fillStyle='#a83e40';ctx.beginPath();ctx.arc(0,-34,17,Math.PI,0);ctx.fill();
     ctx.strokeStyle='#ffbc67';ctx.lineWidth=3;ctx.beginPath();ctx.moveTo(-14,-34);ctx.lineTo(-9,-44);ctx.lineTo(-2,-36);ctx.lineTo(5,-46);ctx.lineTo(13,-34);ctx.stroke();
   }else if(acc==='void-crown'){
     ctx.fillStyle='#603a9a';ctx.beginPath();ctx.moveTo(-17,-32);ctx.lineTo(-14,-48);ctx.lineTo(-4,-39);ctx.lineTo(0,-54);ctx.lineTo(9,-40);ctx.lineTo(17,-47);ctx.lineTo(16,-32);ctx.closePath();ctx.fill();
     ctx.strokeStyle='#dbb1ff';ctx.lineWidth=2;ctx.stroke();
   }
   // Action-specific expression marks; avoid expensive gradients/particle spawning.
   if(!reduced&&quality!=='low'&&pose){
     const age=pose.age||0;
     if(pose.kind==='pickup'||pose.kind==='shield'){
       ctx.fillStyle=pose.kind==='shield'?'#70ffdb':'#ffeb8c';
       for(let i=0;i<3;i++){const a=i*2.094+age*5;ctx.beginPath();ctx.arc(Math.cos(a)*24,Math.sin(a)*18-12,2,0,6.283);ctx.fill();}
     }else if(pose.kind==='plant'){
       ctx.strokeStyle='#fff3b5';ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(-16,5);ctx.lineTo(-10,10);ctx.moveTo(16,5);ctx.lineTo(10,10);ctx.stroke();
     }else if(pose.kind==='remote'){
       ctx.strokeStyle='#ff9bdc';ctx.lineWidth=2;ctx.beginPath();ctx.arc(20,-15,5+age*6,-.8,.8);ctx.stroke();
     }else if(pose.kind==='victory'){
       ctx.fillStyle='#ffe983';ctx.beginPath();ctx.moveTo(-22,-37);ctx.lineTo(-19,-43);ctx.lineTo(-15,-38);ctx.lineTo(-19,-34);ctx.fill();
     }
   }
   ctx.restore();
 }
 return {SPECIES,ACCESSORIES,TRAILS,POSES,validAccessory,validTrail,trail,expression,spriteFrame,behind,front};
});

;

/* --- death-recap.js --- */
/* VYRON BOOM ARENA 4.5.2: causa de eliminação padronizada entre servidor e cliente. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaDeathRecap=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const NAMES=Object.freeze({bomb:'Bomba',blocks:'Blocos da arena',meteors:'Meteoro',lava:'Lava vulcânica',surge:'Zona elétrica',unknown:'Eliminação'});
 function bomb(victim,owner,characters=[]){
  const source=(characters||[]).find(c=>c.id===owner||c.netId===owner);
  const isOwn=owner!==undefined&&owner!==null&&(victim?.id===owner||victim?.netId===owner);
  return {kind:'bomb',own:isOwn,by:isOwn?null:(source?.name||null)};
 }
 function storm(mode){return {kind:['meteors','lava'].includes(mode)?mode:'blocks'};}
 function chaos(kind){return {kind:kind==='meteor'?'meteors':kind==='lava'?'lava':'surge'};}
 function describe(cause){
  const kind=Object.hasOwn(NAMES,cause?.kind)?cause.kind:'unknown';
  const name=typeof cause?.by==='string'?cause.by.replace(/[<>]/g,'').trim().slice(0,32):'';
  if(kind==='bomb')return {kind,title:cause?.own?'Sua própria bomba explodiu':name?`Bomba de ${name}`:'Explosão de bomba',description:cause?.own?'Você foi alcançado pela própria explosão.':name?`${name} acertou você com uma explosão.`:'Você foi alcançado pelas chamas de uma bomba.'};
  return {
   kind,
   title:{blocks:'Blocos da arena',meteors:'Impacto de meteoro',lava:'Lava vulcânica',surge:'Zona elétrica',unknown:'Você foi eliminado'}[kind],
   description:{blocks:'Um bloco fechou a casa onde você estava.',meteors:'Um meteoro atingiu a sua posição.',lava:'A lava avançou até a sua posição.',surge:'Você entrou em uma zona elétrica ativa.',unknown:'A partida terminou para o seu personagem.'}[kind]
  };
 }
 return {NAMES,bomb,storm,chaos,describe};
});

;

/* --- character-animation.js --- */
/* VYRON Alpha 2.3.6 — visual state transitions only; never changes gameplay positions. */
(function(root,factory){
 const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;
 if(root)root.BoomArenaCharacterAnimation=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const SPECIES=['hamster','rabbit','fox','cat'];
 const clamp=(value,low,high)=>Math.min(high,Math.max(low,Number.isFinite(value)?value:low));
 const smooth=v=>{const x=clamp(v,0,1);return x*x*(3-2*x);};
 const choreography={hamster:'shuffle-hop',rabbit:'star-jump',fox:'twirl-slide',cat:'paw-wave',mascot:'samba-spin'};
 function celebrate(animal,time,reduced=false,quality='auto'){
  const kind=choreography[animal]||choreography.hamster;
  if(reduced||quality==='low')return {kind,dx:0,dy:0,tilt:0,scaleX:1,scaleY:1};
  const t=Number.isFinite(time)?time:0;
  switch(kind){
   case 'star-jump':{
    const jump=Math.max(0,Math.sin(t*6.6));
    return {kind,dx:Math.sin(t*3.3)*1.8,dy:-jump*jump*15,tilt:Math.sin(t*3.4)*.085,scaleX:1.02+jump*.05,scaleY:.98-jump*.04};
   }
   case 'twirl-slide':return {kind,dx:Math.sin(t*4.4)*6.4,dy:-Math.abs(Math.sin(t*8.2))*4.6,tilt:Math.sin(t*8.8)*.34,scaleX:1.01,scaleY:1};
   case 'paw-wave':return {kind,dx:Math.sin(t*3.1)*2.6,dy:-Math.abs(Math.sin(t*5.2))*3.2,tilt:Math.sin(t*5.4)*.13,scaleX:.98,scaleY:1.05};
   case 'samba-spin':return {kind,dx:Math.sin(t*6.8)*4.4,dy:-Math.abs(Math.sin(t*6.8))*5.4,tilt:Math.sin(t*10.2)*.22,scaleX:1.04,scaleY:.96};
   default:return {kind,dx:Math.sin(t*10.4)*4,dy:-Math.abs(Math.sin(t*9.4))*8.2,tilt:Math.sin(t*10.1)*.14,scaleX:1.06,scaleY:.95};
  }
 }
 function create(){
  const state=new Map();
  function clear(){state.clear();}
  function step(key,moving,time,{reduced=false,quality='auto'}={}){
   const id=String(key??'player');const t=Number.isFinite(time)?time:0;
   let s=state.get(id);
   if(!s){s={t,energy:moving?1:0,wasMoving:Boolean(moving),changed:t};state.set(id,s);}
   const dt=clamp(t-s.t,0,.10);s.t=t;
   if(Boolean(moving)!==s.wasMoving){s.wasMoving=Boolean(moving);s.changed=t;}
   const tau=moving?.085:.20;
   s.energy=clamp(s.energy+(Number(moving)-s.energy)*(1-Math.exp(-dt/tau)),0,1);
   if(reduced||quality==='low')s.energy=moving?1:0;
   const since=clamp(t-s.changed,0,10),settle=!moving&&s.energy>.025?Math.sin(Math.PI*clamp(since/.3,0,1))*(1-smooth(since/.3)):0;
   const phase=moving?(since<.15?'starting':'walking'):(s.energy>.05?'stopping':'idle');
   // Never let temporary bot IDs accumulate indefinitely after reconnection/matches.
   if(state.size>40){for(const [k,v] of state)if(k!==id&&t-v.t>8)state.delete(k);if(state.size>40)state.delete(state.keys().next().value);}
   return {phase,energy:s.energy,settle,changedAt:s.changed};
  }
  function size(){return state.size;}
  return {step,clear,size};
 }
 function inDanger({flames=[],bombs=[]},x,y){
  if(!Number.isFinite(x)||!Number.isFinite(y))return false;
  if(flames.some(f=>f.x===x&&f.y===y))return true;
  return bombs.some(b=>Number.isFinite(b.age)&&Number.isFinite(b.fuse)&&b.fuse-b.age<.85&&Math.abs(b.x-x)+Math.abs(b.y-y)<=2);
 }
 return {create,celebrate,inDanger,choreography,clamp};
});

;

/* --- character-preview.js --- */
/* Alpha 2.3.6: live sprite preview in the wardrobe and at the victory screen.
   One bounded animation loop, paused whenever both canvases are hidden. */
(() => {
 'use strict';
 const shop=document.getElementById('shopModal'),canvas=document.getElementById('shopAnimatedCanvas');
 const medal=document.getElementById('victoryCharacterCanvas');
 if(!shop||!canvas||!medal)return;
 let mode='walk',direction='down',frameId=0,last=0,victory=null,fireworks=[],lastBurst=0;
  const mounts=window.BoomArenaMountArt,side=window.BoomArenaSideArt,catalog=window.BoomArenaShopCatalog;
 const heroV3=window.BoomArenaHeroV3;
 const sprite=window.BoomArenaSprites,art=window.BoomArenaPlayerArt,anim=window.BoomArenaCharacterAnimation,mascots=window.BoomArenaMascots;
 const reduced=()=>window.matchMedia?.('(prefers-reduced-motion: reduce)')?.matches||false;
 const econ=()=>window.matchMedia?.('(max-width: 680px)')?.matches||false;
 const getSelection=()=>window.BoomArenaCosmetics?.getSelection?.()||{animal:'hamster',skin:'classic',accessory:'none'};

 const FW_COLORS=['#ffd86a','#ff8fb2','#7ef2ff','#8fff9b','#c7a7ff','#ffb36d'];
 const rand=(a,b)=>a+Math.random()*(b-a);
 function spawnFirework(t=0){
  const left=Math.random()<.5;
  const burst={x:left?rand(28,55):rand(95,122),y:rand(26,58),age:0,ttl:rand(1.15,1.6),ring:Math.random()<.6,embers:[]};
  const total=reduced()?12:18+Math.floor(Math.random()*10);
  for(let i=0;i<total;i++){
   const angle=(Math.PI*2*i)/total+rand(-.16,.16),speed=rand(24,58);
   burst.embers.push({x:0,y:0,vx:Math.cos(angle)*speed,vy:Math.sin(angle)*speed,color:FW_COLORS[(i+Math.floor(Math.random()*FW_COLORS.length))%FW_COLORS.length],size:rand(1.8,3.6),trail:rand(.25,.9)});
  }
  fireworks.push(burst);if(fireworks.length>7)fireworks.shift();lastBurst=t;
 }
 function updateFireworks(dt,t){
  if(victory&&t-lastBurst>(reduced()?1.6:.82))spawnFirework(t);
  fireworks=fireworks.filter(f=>{
   f.age+=dt;
   for(const ember of f.embers){ember.x+=ember.vx*dt;ember.y+=ember.vy*dt;ember.vx*=Math.exp(-dt*.45);ember.vy=ember.vy*Math.exp(-dt*.28)+28*dt;}
   return f.age<f.ttl;
  });
 }
 function drawFireworks(ctx,w,h){
  if(!fireworks.length)return;
  ctx.save();
  for(const f of fireworks){
   const life=Math.max(0,1-f.age/f.ttl),glow=.25+.55*life;
   if(f.ring){ctx.globalAlpha=.13*life;ctx.strokeStyle='#fff5cf';ctx.lineWidth=2;ctx.beginPath();ctx.arc(f.x,f.y,(1-life)*20+8,0,Math.PI*2);ctx.stroke();}
   for(const e of f.embers){
    ctx.globalAlpha=Math.min(.95,life*.95);
    ctx.strokeStyle=e.color;ctx.lineWidth=Math.max(1,e.size*.55);
    ctx.beginPath();ctx.moveTo(f.x+e.x,f.y+e.y);ctx.lineTo(f.x+e.x-e.vx*.012*e.trail,f.y+e.y-e.vy*.012*e.trail);ctx.stroke();
    ctx.fillStyle=e.color;ctx.beginPath();ctx.arc(f.x+e.x,f.y+e.y,e.size*life,0,Math.PI*2);ctx.fill();
   }
   ctx.globalAlpha=glow*.35;ctx.fillStyle='#fff7cf';ctx.beginPath();ctx.arc(f.x,f.y,4+12*(1-life),0,Math.PI*2);ctx.fill();
  }
  ctx.restore();
 }
 function draw(target,selection,kind='walk',dir='down',t=0){
  const ctx=target.getContext('2d');if(!ctx)return;
  const w=target.width,h=target.height;ctx.clearRect(0,0,w,h);
  if(kind==='victory'){
   const sky=ctx.createLinearGradient(0,0,0,h);sky.addColorStop(0,'#102847');sky.addColorStop(.55,'#12324b');sky.addColorStop(1,'#0d2235');
   ctx.fillStyle=sky;ctx.fillRect(0,0,w,h);
   drawFireworks(ctx,w,h);
  }
  ctx.save();ctx.translate(w/2,h*.57);
  ctx.fillStyle=kind==='victory'?'#0f3550':'#0c283a';ctx.beginPath();ctx.ellipse(0,28,46,11,0,0,Math.PI*2);ctx.fill();
  if(kind==='victory'){ctx.globalAlpha=.18;ctx.fillStyle='#ffe47a';ctx.fillRect(-52,24,104,7);ctx.globalAlpha=1;}
  const calm=reduced();const playing=!calm&&kind==='walk';
  const pose=kind==='victory'?{kind:'victory',age:t,progress:(t%1)}:kind==='wave'?{kind:'pickup',age:t%1,progress:t%1}:null;
  const wave=pose?.kind==='victory'?anim?.celebrate(selection.animal,t,calm,'high'):{dx:0,dy:0,tilt:0,scaleX:1,scaleY:1};
  const stride=playing?Math.abs(Math.sin(t*11))*4:0;
  ctx.translate(wave.dx||0,(wave.dy||0)-stride);ctx.rotate(wave.tilt||0);ctx.scale(wave.scaleX||1,wave.scaleY||1);
  ctx.scale(1.66,1.66);
  const mountPose=kind==='victory'?'victory':'idle';
  mounts?.draw(ctx,{mount:selection.mount||'none',time:t,moving:playing,facing:dir,pose:mountPose,quality:'high',reduced:calm});
  if(selection.mount&&selection.mount!=='none'){ctx.translate(0,mounts?.riderOffsetY(selection.mount,t,playing,mountPose,'high',calm)||0);ctx.scale(.91,.91);}
  if(selection.animal==='mascot'){ctx.save();ctx.filter=catalog?.FILTER_SKIN(selection.skin)||'none';mascots.draw(ctx,selection.mascotParts,catalog?.BASE_SKIN(selection.skin)||selection.skin,dir,playing?1:0,t);ctx.restore();art?.front(ctx,{animal:'mascot',accessory:selection.accessory||'none',facing:dir,time:t,pose,moving:playing,reduced:calm,quality:'high'});ctx.restore();return;}
  if(heroV3?.enabled()){
   ctx.save();ctx.filter=catalog?.FILTER_SKIN(selection.skin)||'none';
   heroV3.draw(ctx,{animal:selection.animal,skin:catalog?.BASE_SKIN(selection.skin)||selection.skin,facing:dir,time:t,moving:playing,pose,reduced:calm,quality:'high'});ctx.restore();
   art?.front(ctx,{animal:selection.animal,accessory:selection.accessory||'none',facing:dir,time:t,pose,moving:playing,reduced:calm,quality:'high'});
   ctx.restore();return;
  }
  art?.behind(ctx,selection.animal,t,pose,'high',calm);
  const f=kind==='walk'&&!calm?1+(Math.floor(t*9)%3):kind==='victory'&&!calm?1+(Math.floor(t*7)%3):0;
  const ok=sprite?.draw(ctx,selection.animal,selection.skin,dir,f,-29,-40,58);
  if(!ok){ctx.font='32px sans-serif';ctx.textAlign='center';ctx.fillText(({hamster:'🐹',rabbit:'🐰',fox:'🦊',cat:'🐱'})[selection.animal]||'🐹',0,-3);}
  art?.front(ctx,{animal:selection.animal,accessory:selection.accessory||'none',facing:dir,time:t,pose,moving:playing,reduced:calm,quality:'high'});side?.draw(ctx,selection.animal,dir,t,playing,selection.skin,calm);
  ctx.restore();
 }
 function showVictory(selection){victory={...getSelection(),...selection};fireworks=[];lastBurst=0;spawnFirework(0);spawnFirework(.2);medal.hidden=false;document.getElementById('outcomeSymbol').hidden=true;start();}
 function hideVictory(){victory=null;fireworks=[];medal.hidden=true;document.getElementById('outcomeSymbol').hidden=false;stopIfHidden();}
 function running(){return !shop.hidden||!!victory;}
 function frame(timestamp){
  frameId=0;if(!running())return;
  const minDelay=reduced()?220:econ()?45:33;
  if(timestamp-last>=minDelay){const t=timestamp/1000,dt=Math.max(0,Math.min(.06,(timestamp-last)/1000||0));last=timestamp;
   updateFireworks(dt,t);
   if(!shop.hidden)draw(canvas,window.BoomArenaCosmetics?.getPreviewSelection?.()||getSelection(),mode,direction,t);
   if(victory)draw(medal,victory,'victory','down',t);
  }
  frameId=requestAnimationFrame(frame);
 }
 function start(){if(!frameId)frameId=requestAnimationFrame(frame);}
 function stopIfHidden(){if(!running()&&frameId){cancelAnimationFrame(frameId);frameId=0;}}
 for(const b of document.querySelectorAll('[data-preview-mode]'))b.addEventListener('click',()=>{
  mode=b.dataset.previewMode;document.querySelectorAll('[data-preview-mode]').forEach(node=>{const chosen=node===b;node.classList.toggle('selected',chosen);node.setAttribute('aria-pressed',String(chosen));});start();
 });
 for(const b of document.querySelectorAll('[data-preview-direction]'))b.addEventListener('click',()=>{
  direction=b.dataset.previewDirection;document.querySelectorAll('[data-preview-direction]').forEach(node=>{const chosen=node===b;node.classList.toggle('selected',chosen);node.setAttribute('aria-pressed',String(chosen));});start();
 });
 const styleBtn=document.getElementById('heroV3StyleToggle');
 if(styleBtn){
  const update=()=>{const enabled=heroV3?.enabled()!==false;styleBtn.textContent=enabled?'🎨 Visual 4.0 · Alternar para clássico':'🐾 Visual clássico · Ativar 4.0';styleBtn.setAttribute('aria-pressed',String(enabled));};
  styleBtn.addEventListener('click',()=>{heroV3?.setEnabled(!heroV3.enabled());update();start();});update();
 }
 for(const id of ['openShopBtn','headerShopBtn'])document.getElementById(id)?.addEventListener('click',start);
 for(const id of ['shopClose','shopBackdrop'])document.getElementById(id)?.addEventListener('click',stopIfHidden);
 shop.addEventListener('keydown',event=>{if(event.key==='Escape')requestAnimationFrame(stopIfHidden);});
 window.BoomArenaCharacterPreview={draw,showVictory,hideVictory};
})();

;

/* --- pickup-art.js --- */
/* VYRON Alpha 2.3.21 — Uma única linguagem visual para itens coletáveis e a legenda.
 * Arte original em Canvas, sem imagens externas, sem dependências e sem mudar atributos.
 */
(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaPickupArt=api;
})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const TYPES=Object.freeze({
    speed:Object.freeze({name:'Tênis laranja',effect:'Aumenta a velocidade',color:'#ff9f20',dark:'#904319'}),
    fire:Object.freeze({name:'Chama maior',effect:'Aumenta o alcance da explosão',color:'#ff6a3d',dark:'#962c31'}),
    bomb:Object.freeze({name:'Mais bombas',effect:'Aumenta o número de bombas',color:'#c18afa',dark:'#613c9d'}),
    slide:Object.freeze({name:'Chute de bomba',effect:'Permite empurrar bombas',color:'#91db6d',dark:'#287b54'}),
    shield:Object.freeze({name:'Escudo',effect:'Protege contra uma explosão',color:'#56bbfa',dark:'#1c5691'}),
    dash:Object.freeze({name:'Impulso',effect:'Deslocamento rápido por duas casas',color:'#f6a3ff',dark:'#893bb7'}),
    remote:Object.freeze({name:'Detonação remota',effect:'Detona a bomba pelo controle',color:'#59ddf4',dark:'#167e98'}),
    freeze:Object.freeze({name:'Gelo temporário',effect:'Congela por 2 segundos bombas a até 3 casas',color:'#b4f3ff',dark:'#2c80b1'}),
    skull:Object.freeze({name:'Caveira roxa',effect:'Reduz temporariamente a velocidade',color:'#ad65ce',dark:'#362049',negative:true}),
    skullgreen:Object.freeze({name:'Caveira verde',effect:'Permite apenas uma bomba temporariamente',color:'#86d978',dark:'#26673d',negative:true}),
    skullred:Object.freeze({name:'Caveira vermelha',effect:'Inverte os comandos por alguns segundos',color:'#ff707c',dark:'#8f2937',negative:true}),
    skullorange:Object.freeze({name:'Caveira laranja',effect:'Diminui o alcance de bombas recém-plantadas',color:'#ffb65a',dark:'#a34b25',negative:true}),
    skullblue:Object.freeze({name:'Caveira azul',effect:'Impõe uma recarga entre bombas plantadas',color:'#8bdaff',dark:'#205e9d',negative:true}),
    spark:Object.freeze({name:'Bomba Mau Contato',effect:'Pavio aleatório entre 0,65 e 5 segundos',color:'#ffe77e',dark:'#9e6b20'}),
    flare:Object.freeze({name:'Bomba solar',effect:'Bomba com alcance ampliado',color:'#ffb45a',dark:'#a44227'}),
    titan:Object.freeze({name:'Bomba Titã',effect:'Bomba de grande alcance',color:'#ba93ff',dark:'#5d3489'})
  });
  function circle(ctx,x,y,r,color){ctx.beginPath();ctx.arc(x,y,r,0,Math.PI*2);ctx.fillStyle=color;ctx.fill();}
  function poly(ctx,points,fill,stroke,width=1){ctx.beginPath();ctx.moveTo(points[0][0],points[0][1]);for(let i=1;i<points.length;i++)ctx.lineTo(points[i][0],points[i][1]);ctx.closePath();if(fill){ctx.fillStyle=fill;ctx.fill();}if(stroke){ctx.strokeStyle=stroke;ctx.lineWidth=width;ctx.stroke();}}
  function round(ctx,x,y,w,h,r,color){ctx.fillStyle=color;ctx.beginPath();if(ctx.roundRect)ctx.roundRect(x,y,w,h,r);else ctx.rect(x,y,w,h);ctx.fill();}
  function stroke(ctx,points,color,width=2){ctx.beginPath();ctx.moveTo(points[0][0],points[0][1]);for(let i=1;i<points.length;i++)ctx.lineTo(points[i][0],points[i][1]);ctx.lineWidth=width;ctx.strokeStyle=color;ctx.lineCap='round';ctx.lineJoin='round';ctx.stroke();}
  function shoe(ctx,x,y,angle){
    ctx.save();ctx.translate(x,y);ctx.rotate(angle);
    // Tenis laranja com sola branca e cadarços claros: leitura direta da função.
    poly(ctx,[[-10,-4],[-5,-8],[3,-6],[6,-2],[11,0],[13,6],[9,8],[-11,8],[-13,5]],'#fff9ea','#7c3718',1.5);
    poly(ctx,[[-10,-5],[-4,-9],[3,-7],[7,-2],[12,1],[11,5],[-12,5]],'#ff902d','#b74e18',1.2);
    poly(ctx,[[4,-5],[7,-1],[11,1],[11,5],[4,5]],'#ffd34e');
    stroke(ctx,[[-7,-3],[-1,-1]],'#fff9f2',1.8);
    stroke(ctx,[[-6,0],[1,1]],'#fff9f2',1.7);
    ctx.restore();
  }
  function bomb(ctx,x,y,r=7){circle(ctx,x,y,r,'#202c48');circle(ctx,x-r*.3,y-r*.35,r*.32,'#6c7e9f');round(ctx,x-1.8,y-r-4,4,5,1,'#eee7c9');stroke(ctx,[[x,y-r-3],[x+3,y-r-7],[x+6,y-r-5]],'#ffd16a',1.4);circle(ctx,x+6,y-r-6,2,'#ffc842');}
  function flame(ctx){
    poly(ctx,[[0,-13],[6,-3],[5,2],[10,-1],[10,6],[5,12],[-4,12],[-10,6],[-8,-2],[-5,2]],'#ffda65','#a63d21',1.5);
    poly(ctx,[[0,-5],[5,5],[3,10],[-2,10],[-4,6]],'#fff6bd');
  }
  function symbol(ctx,type){
    ctx.save();ctx.lineJoin='round';ctx.lineCap='round';
    if(type==='speed'){
      stroke(ctx,[[-14,3],[-10,3]],'#fff6c9',2);
      stroke(ctx,[[-15,8],[-10,8]],'#fff6c9',1.5);
      ctx.save();ctx.translate(-6,-4);ctx.scale(.76,.76);shoe(ctx,0,0,-.20);ctx.restore();
      ctx.save();ctx.translate(7,5);ctx.scale(.76,.76);shoe(ctx,0,0,.20);ctx.restore();
    }else if(type==='fire')flame(ctx);
    else if(type==='bomb'){
      bomb(ctx,-6,4,7);bomb(ctx,7,0,7);circle(ctx,-5,4,1.6,'#bdc7dc');
    }else if(type==='slide'){
      poly(ctx,[[-14,-9],[-6,-8],[-3,1],[1,3],[5,3],[6,8],[-13,8]],'#e28a35','#5e3c22',1.5);
      round(ctx,-15,7,23,3,2,'#fff4e7');bomb(ctx,11,8,4);
      stroke(ctx,[[0,-4],[7,-2]],'#fff4a0',2);
    }else if(type==='shield'){
      poly(ctx,[[0,-12],[11,-7],[9,4],[5,10],[0,13],[-5,10],[-9,4],[-11,-7]],'#2479c8','#fff8dc',2.5);
      stroke(ctx,[[-1,-8],[-1,7]],'#a0eeff',2.5);stroke(ctx,[[-1,7],[6,3]],'#a0eeff',2.4);
    }else if(type==='dash'){
      stroke(ctx,[[-14,6],[-5,6]],'#ffebc4',2.3);
      stroke(ctx,[[-13,0],[-8,0]],'#ffebc4',2);
      poly(ctx,[[-4,-12],[8,-12],[1,-2],[10,-2],[-5,13],[-1,2],[-10,2]],'#fff0aa','#ab47ac',1.3);
    }else if(type==='remote'){
      round(ctx,-9,-6,18,19,4,'#1b364b');round(ctx,-7,-4,14,15,3,'#c8eff3');
      circle(ctx,0,5,4,'#ef5b55');circle(ctx,0,5,2,'#ffb4a6');
      stroke(ctx,[[0,-6],[0,-12],[5,-14]],'#273b55',2.5);
      stroke(ctx,[[9,-8],[13,-12]],'#fff7bf',1.7);stroke(ctx,[[10,-3],[15,-4]],'#fff7bf',1.7);
    }else if(type==='freeze'){
      circle(ctx,0,0,11,'#e2faff');
      for(let a=0;a<6;a++){const ang=a*Math.PI/3,dx=Math.cos(ang),dy=Math.sin(ang);stroke(ctx,[[0,0],[dx*12,dy*12]],'#318ebc',2.5);stroke(ctx,[[dx*7,dy*7],[dx*9-dy*4,dy*9+dx*4]],'#318ebc',1.7);}
    }else if(type.startsWith('skull')){
      circle(ctx,0,-2,11,'#fff6f6');round(ctx,-7,1,14,10,3,'#fff6f6');
      const eye=type==='skullgreen'?'#24683c':type==='skullred'?'#922739':type==='skullorange'?'#963d24':type==='skullblue'?'#225b9c':'#47265e';
      circle(ctx,-4,-2,3,eye);circle(ctx,4,-2,3,eye);
      poly(ctx,[[0,1],[-2,4],[2,4]],'#47265e');
      stroke(ctx,[[-4,9],[-4,6],[0,9],[0,6],[4,9],[4,6]],'#5c3981',1.2);
    }else if(type==='spark'){
      bomb(ctx,0,4,10);for(let a=0;a<5;a++){const ang=-Math.PI/2+a*Math.PI*2/5;const dx=Math.cos(ang),dy=Math.sin(ang);stroke(ctx,[[dx*10,dy*10-2],[dx*16,dy*16-2]],'#fff8a0',2.5);}circle(ctx,-4,-2,2.2,'#fff8c5');
    }else if(type==='flare'){
      circle(ctx,0,2,9,'#f8df6e');for(let i=0;i<8;i++){const a=i*Math.PI/4;stroke(ctx,[[Math.cos(a)*11,2+Math.sin(a)*11],[Math.cos(a)*15,2+Math.sin(a)*15]],'#fff8d3',2.3);}
      flame(ctx);
    }else if(type==='titan'){
      poly(ctx,[[-11,-7],[-6,-12],[6,-12],[12,-6],[11,8],[5,12],[-6,12],[-12,7]],'#503378','#f6d9ff',2);
      poly(ctx,[[0,-10],[4,-1],[11,0],[4,4],[0,13],[-4,4],[-11,0],[-4,-1]],'#ffd4ff');
    }
    ctx.restore();
  }
  function draw(ctx,x,y,type,time=0,scale=1){
    if(!ctx||!TYPES[type])return false;
    const m=TYPES[type],pulse=1+.035*Math.sin((Number(time)||0)*4),s=scale*pulse;
    ctx.save();ctx.translate(x,y);ctx.scale(s,s);
    ctx.shadowColor=m.color;ctx.shadowBlur=7;
    circle(ctx,1,3,17,'#061526a8');ctx.shadowBlur=0;
    circle(ctx,0,0,16,m.dark);
    const gradient=typeof ctx.createRadialGradient==='function'?ctx.createRadialGradient(-7,-8,2,0,1,19):null;
    if(gradient){gradient.addColorStop(0,'#ffffff');gradient.addColorStop(.18,m.color);gradient.addColorStop(1,m.dark);circle(ctx,0,-1,14,gradient);}else circle(ctx,0,-1,14,m.color);
    ctx.save();ctx.scale(.85,.85);symbol(ctx,type);ctx.restore();
    ctx.globalAlpha=.55;ctx.beginPath();ctx.ellipse(-7,-10,4,2,-.5,0,Math.PI*2);ctx.fillStyle='#ffffff';ctx.fill();
    if(m.negative){ctx.globalAlpha=.8;ctx.strokeStyle='#fdc5fc';ctx.lineWidth=1.4;ctx.beginPath();ctx.arc(0,0,18+Math.sin((Number(time)||0)*3)*1,0,Math.PI*2);ctx.stroke();}
    ctx.restore();return true;
  }
  function renderGuide(doc){if(!doc)return 0;let count=0;doc.querySelectorAll('canvas[data-pickup-preview]').forEach(canvas=>{
    const type=canvas.getAttribute('data-pickup-preview'),ctx=canvas.getContext('2d');if(!ctx||!TYPES[type])return;
    const width=canvas.width||48,height=canvas.height||48;ctx.clearRect(0,0,width,height);
    if(draw(ctx,width/2,height/2,type,0,Math.min(width,height)/39))count++;
  });return count;}
  if(typeof document!=='undefined'){
    if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',()=>renderGuide(document),{once:true});
    else renderGuide(document);
  }
  return Object.freeze({TYPES,ids:Object.freeze(Object.keys(TYPES)),draw,renderGuide});
});

;

/* --- music-tracks.js --- */
/* VYRON BOOM ARENA — trilhas originais fornecidas para o jogo; carregamento sob demanda. */
(function(root,factory){
  const api=factory();
  if(typeof module==='object'&&module.exports)module.exports=api;
  if(root)root.BoomArenaMusic=api;
})(typeof globalThis!=='undefined'?globalThis:null,function(){
  'use strict';
  const TRACKS=Object.freeze({
    menu:'assets/audio/vyron-menu.mp3?v=2326',
    battle:'assets/audio/vyron-battle.mp3?v=2326',
    boss:'assets/audio/vyron-boss.mp3?v=2325'
  });
  const clamp=n=>Math.max(0,Math.min(1,Number.isFinite(+n)?+n:0));
  function create({AudioCtor=(typeof Audio!=='undefined'?Audio:null),fadeMs=450,onError=()=>{}}={}){
    const players=new Map(),errors=new Set();
    let mode='menu',current=null,enabled=true,unlocked=false,hidden=false,ducked=false,volume=.35;
    let ticker=null,generation=0;
    const target=()=>enabled&&!hidden?clamp(volume)*(ducked?.28:1):0;
    function stopFade(){if(ticker!==null){clearInterval(ticker);ticker=null;}}
    function pauseAll(){generation++;stopFade();for(const p of players.values()){p.pause();p.volume=0;}current=null;}
    function get(name){
      if(!AudioCtor||errors.has(name))return null;
      if(players.has(name))return players.get(name);
      const p=new AudioCtor();p.preload='none';p.loop=true;p.volume=0;
      p.src=(typeof window!=='undefined'&&window.__VYRON_AUDIO_EMBEDDED?.[name])||TRACKS[name];
      // Edição TikTok dentro do VYRON Estúdio: a música vai para a mistura da live, não direto para os alto-falantes.
      try{if(typeof window!=='undefined'&&typeof window.__VYRON_AUDIO_ROUTE==='function')window.__VYRON_AUDIO_ROUTE(p);}catch(_){}
      p.addEventListener?.('error',()=>{errors.add(name);if(current===name){p.pause();current=null;}onError(name);});
      players.set(name,p);return p;
    }
    function play(name){
      const p=get(name);if(!p)return null;
      try{const result=p.play();if(result?.catch)result.catch(err=>{
        // Um bloqueio de autoplay não é arquivo inválido; tentar novamente com interação.
        if(err?.name!=='NotAllowedError'&&err?.name!=='AbortError'){
          errors.add(name);if(current===name)current=null;onError(name);
        }
      });return p;}catch(err){if(err?.name!=='NotAllowedError'){errors.add(name);onError(name);}return null;}
    }
    function sync(){
      if(!unlocked||!enabled||hidden||volume<=0){pauseAll();return;}
      if(current===mode){const p=players.get(mode);if(p){p.volume=target();if(p.paused)play(mode);}return;}
      for(const [name,p] of players){if(name!==mode&&name!==current){p.pause();p.currentTime=0;p.volume=0;}}
      const previous=current?players.get(current):null;
      const next=play(mode);if(!next)return;
      generation++;const token=generation;stopFade();
      const previousVol=previous?.volume||0;
      current=mode;
      if(previous&&previous!==next){
        next.volume=0;
        const started=Date.now(),duration=Math.max(50,fadeMs);
        ticker=setInterval(()=>{
          if(token!==generation){stopFade();return;}
          const f=Math.min(1,(Date.now()-started)/duration);
          if(previous)previous.volume=clamp(previousVol*(1-f));
          next.volume=clamp(target()*f);
          if(f>=1){stopFade();previous?.pause();if(previous)previous.currentTime=0;}
        },40);
      }else{next.volume=target();}
    }
    return Object.freeze({
      setMode(value){const normalized=Object.hasOwn(TRACKS,value)?value:'menu';if(normalized===mode)return;mode=normalized;sync();},
      unlock(){if(!unlocked)unlocked=true;sync();},
      setEnabled(value){if(enabled===!!value)return;enabled=!!value;sync();},
      setVolume(value){const v=clamp(value);if(v===volume)return;volume=v;sync();},
      setDucked(value){if(ducked===!!value)return;ducked=!!value;sync();},
      setHidden(value){if(hidden===!!value)return;hidden=!!value;sync();},
      status(){return {mode,current,enabled,unlocked,hidden,volume,ducked,loaded:[...players.keys()],failed:[...errors],playing:!!(current&&!players.get(current)?.paused)};},
      dispose(){pauseAll();for(const p of players.values()){p.removeAttribute?.('src');p.load?.();}players.clear();}
    });
  }
  return Object.freeze({TRACKS,create});
});

;

/* --- performance-governor.js --- */
/* VYRON 4.0 — dynamic *render* pacing; simulation ticks stay independent. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaPerformance=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 const clamp=(n,a,b)=>Math.max(a,Math.min(b,n));
 function create({quality='auto',lowPower=false}={}){
  let mode=quality,eco=!!lowPower,frameMs=0,slowSeconds=0,goodSeconds=0,observed=60,renderFps=60,lastTimestamp=0;
  function base(){return mode==='low'||(mode==='auto'&&eco)?30:60;}
  function target(){return Math.min(base(),renderFps);}
  function reset(){frameMs=0;slowSeconds=0;goodSeconds=0;lastTimestamp=0;renderFps=base();observed=60;}
  function configure(quality,lowPower){mode=['auto','high','low'].includes(quality)?quality:'auto';eco=!!lowPower;reset();}
  function sample(timestamp,active=true){
   if(!Number.isFinite(timestamp))return target();
   if(!lastTimestamp){lastTimestamp=timestamp;return target();}
   const delta=timestamp-lastTimestamp;lastTimestamp=timestamp;
   if(!active||delta>250||delta<=0){slowSeconds=0;goodSeconds=0;return target();}
   const seconds=clamp(delta/1000,0,.1);
   frameMs=frameMs?frameMs*.92+delta*.08:delta;
   observed=Math.round(clamp(1000/Math.max(1,frameMs),1,120));
   // Auto mode only. Require sustained overload / sustained recovery to prevent flicker.
   if(mode==='auto'){
    if(observed<renderFps*.78){slowSeconds+=seconds;goodSeconds=0;}
    else if(observed>renderFps*.93){goodSeconds+=seconds;slowSeconds=0;}
    else{slowSeconds=Math.max(0,slowSeconds-seconds);goodSeconds=0;}
    if(slowSeconds>4){renderFps=renderFps===60?45:30;slowSeconds=0;}
    if(goodSeconds>12&&renderFps<base()){renderFps=Math.min(base(),renderFps===30?45:60);goodSeconds=0;}
   }
   return target();
  }
  reset();
  return Object.freeze({configure,sample,reset,target,interval:()=>1000/target(),status:()=>({fps:observed,target:target(),quality:mode,eco})});
 }
 return Object.freeze({create});
});

;

/* --- arena-remix.js --- */
/* VYRON 4.0 — map rotation for SOLO matches only. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaRemix=api;})(typeof globalThis!=='undefined'?globalThis:null,function(){
 'use strict';
 function next(current,maps,random=Math.random){
  const valid=Array.isArray(maps)?[...new Set(maps.filter(v=>typeof v==='string'&&v.length<=24))]:[];
  if(!valid.length)return current;
  const choices=valid.filter(v=>v!==current);
  if(!choices.length)return valid[0];
  const value=Number(random());const fraction=Number.isFinite(value)?Math.min(.999999,Math.max(0,value)):0;
  return choices[Math.floor(fraction*choices.length)];
 }
 return Object.freeze({next});
});

;

/* --- stream-stones.js --- */
/* VYRON BOOM STREAM 1.5.0 — grade do Bomberman clássico.
 * Paredes indestrutíveis internas somente nas casas (x par, y par),
 * com remoção aleatória de 25% antes da partida. Apenas edição Stream.
 * Borda, spawns, saídas de emergência, portais e item especial protegidos.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStreamStones=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const DIRECTIONS=[[1,0],[-1,0],[0,1],[0,-1]];
 const key=(x,y)=>`${x},${y}`;
 const traversable=t=>t===0||t===2||t===3;
 const isClassicPillar=(x,y)=>x%2===0&&y%2===0;
 function countComponents(tiles){
  const height=tiles.length,width=tiles[0]?.length||0,seen=new Set();let count=0;
  for(let y=1;y<height-1;y++)for(let x=1;x<width-1;x++){
   if(!traversable(tiles[y][x])||seen.has(key(x,y)))continue;
   count++;const queue=[[x,y]];seen.add(key(x,y));
   for(let index=0;index<queue.length;index++)for(const [dx,dy] of DIRECTIONS){
    const nx=queue[index][0]+dx,ny=queue[index][1]+dy,id=key(nx,ny);
    if(nx>0&&ny>0&&nx<width-1&&ny<height-1&&traversable(tiles[ny][nx])&&!seen.has(id)){seen.add(id);queue.push([nx,ny]);}
   }
  }
  return count;
 }
 function accessibleStarts(tiles,starts){
  if(!starts?.length)return true;
  const [[x,y],...rest]=starts;
  if(!traversable(tiles[y]?.[x]))return false;
  const seen=new Set([key(x,y)]),queue=[[x,y]];
  for(let index=0;index<queue.length;index++)for(const [dx,dy] of DIRECTIONS){
   const nx=queue[index][0]+dx,ny=queue[index][1]+dy,id=key(nx,ny);
   if(nx>0&&ny>0&&ny<tiles.length-1&&nx<tiles[0].length-1&&traversable(tiles[ny][nx])&&!seen.has(id)){seen.add(id);queue.push([nx,ny]);}
  }
  return rest.every(([sx,sy])=>seen.has(key(sx,sy)));
 }
 function applyClassicStones(tiles,{starts=[],portals=[],skull=null,scenery=null,hiddenItems=null,random=Math.random,ratio=.25}={}){
  if(!Array.isArray(tiles)||tiles.length<5||!Array.isArray(tiles[0])||tiles[0].length<5||!tiles.every(row=>Array.isArray(row)&&row.length===tiles[0].length))return {removed:0,positions:[],original:0,requested:0,protected:0};
  const height=tiles.length,width=tiles[0].length;
  const inside=(x,y)=>Number.isInteger(x)&&Number.isInteger(y)&&x>0&&y>0&&x<width-1&&y<height-1;
  const protectedCells=new Set();
  const protect=(x,y)=>{if(inside(x,y))protectedCells.add(key(x,y));};
  for(const [x,y] of starts)protect(x,y);
  for(const portal of portals)protect(portal.x,portal.y);
  if(skull)protect(skull.x,skull.y);
  // O desenho clássico já permite circulação pelas linhas ímpares. Não se
  // conserva o contorno orgânico antigo nem se fixa a velha trilha da História.
  // Cada personagem recebe duas saídas livres, sem sacrificar pilares vizinhos.
  const exits=new Set();
  for(const [sx,sy] of starts){
   if(!inside(sx,sy))continue;
   const available=DIRECTIONS.map(([dx,dy])=>[sx+dx,sy+dy]).filter(([x,y])=>inside(x,y)&&!isClassicPillar(x,y));
   // Priorizar saídas que já estão livres, depois completar com caixas quebráveis.
   available.sort((a,b)=>Number(tiles[a[1]][a[0]]!==0)-Number(tiles[b[1]][b[0]]!==0));
   for(const [x,y] of available.slice(0,2))exits.add(key(x,y));
  }
  for(const id of exits)protectedCells.add(id);
  const roll=()=>{const raw=Number(typeof random==='function'?random():0);return Number.isFinite(raw)?Math.max(0,Math.min(.999999999,raw)):0;};
  const candidates=[];
  for(let y=1;y<height-1;y++)for(let x=1;x<width-1;x++){
   const id=key(x,y);
   // Descarta as antigas pedras irregulares da arena e os maciços orgânicos
   // da História. Mantém intactos outros tipos de caixas sempre que possível.
   if(isClassicPillar(x,y)&&!protectedCells.has(id)){
    tiles[y][x]=1;
    candidates.push([x,y]);
   }else if(tiles[y][x]===1){tiles[y][x]=0;}
  }
  for(const id of protectedCells){const [x,y]=id.split(',').map(Number);tiles[y][x]=0;}
  const original=candidates.length;
  const fraction=Number.isFinite(Number(ratio))?Math.max(0,Math.min(1,Number(ratio))):.25;
  const requested=Math.round(original*fraction);
  // Fisher-Yates: sorteio uniforme, sem viés por ordem das pedras.
  for(let i=candidates.length-1;i>0;i--){const j=Math.floor(roll()*(i+1));[candidates[i],candidates[j]]=[candidates[j],candidates[i]];}
  const positions=candidates.slice(0,requested).map(([x,y])=>({x,y}));
  for(const {x,y} of positions)tiles[y][x]=0;
  // Antigas fachadas cenográficas não podem ocultar as novas pedras visíveis.
  scenery?.clear?.();
  // Evita bônus invisíveis dentro de pedras indestrutíveis ou piso vazio.
  if(hiddenItems?.entries)for(const [id] of hiddenItems.entries()){
   const [x,y]=id.split(',').map(Number);
   if(![2,3].includes(tiles[y]?.[x]))hiddenItems.delete(id);
  }
  return {removed:positions.length,positions,original,requested,protected:protectedCells.size};
 }
 // Alias deliberadamente explícito para integrações antigas. Ambos aplicam
 // a grade nova: não usam mais a distribuição antiga do mapa.
 const removeStones=applyClassicStones;
 return Object.freeze({applyClassicStones,removeStones,isClassicPillar,countComponents,accessibleStarts});
});

;

/* --- stream-balance.js --- */
/* VYRON BOOM STREAM 1.6.0 — cadência física de movimento e perfis assimétricos.
 * Apenas edição STREAM. Nenhuma habilidade é criada ou aumentada em
 * relação aos atributos que o personagem teria antes do perfil.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStreamBalance=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 // Passo em segundos (MAIOR = MAIS LENTO). Alcance máximo menor ou igual a 2;
 // chance de ataque, visão e recuperação sempre limitadas ao valor original.
 const PROFILES=Object.freeze([
  Object.freeze({name:'Ágil',      stepFactor:1.00,rangeCap:1,vision:6,attackFactor:.68,reactionFactor:1.25,cooldownFactor:1.20}),
  Object.freeze({name:'Artilheiro',stepFactor:1.23,rangeCap:2,vision:7,attackFactor:.94,reactionFactor:1.30,cooldownFactor:1.08}),
  Object.freeze({name:'Explorador',stepFactor:1.12,rangeCap:1,vision:8,attackFactor:.72,reactionFactor:1.20,cooldownFactor:1.00}),
  Object.freeze({name:'Guardião',  stepFactor:1.20,rangeCap:2,vision:6,attackFactor:.76,reactionFactor:1.00,cooldownFactor:1.24}),
  Object.freeze({name:'Duelista', stepFactor:1.14,rangeCap:2,vision:6,attackFactor:.86,reactionFactor:1.36,cooldownFactor:1.10}),
  Object.freeze({name:'Tático',   stepFactor:1.26,rangeCap:2,vision:8,attackFactor:.96,reactionFactor:1.50,cooldownFactor:1.16})
 ]);
 const randomIndex=(random,count)=>{
  const raw=Number(random());return Math.min(count-1,Math.floor(Math.max(0,Math.min(.999999999,Number.isFinite(raw)?raw:0))*count));
 };
 function shuffledProfiles(random=Math.random){
  const order=PROFILES.slice();for(let i=order.length-1;i>0;i--){const j=randomIndex(random,i+1);[order[i],order[j]]=[order[j],order[i]];}return order;
 }
 function applyProfiles(characters,{story=false,random=Math.random}={}){
  if(!Array.isArray(characters))return [];
  // Os chefões já possuem atributos e ataques específicos; a restauração de
  // 1.2.0 permanece intocada. O herói da campanha mantém a progressão.
  const normal=characters.filter(c=>c&&!c.boss&&(!story||c.id!==0));
  const order=shuffledProfiles(random),assigned=[];
  normal.forEach((actor,i)=>{
   const preset=order[i%order.length];
   const originalStep=Number(actor.step)||.195, originalRange=Math.max(1,Number(actor.range)||2);
   actor.step=Math.max(originalStep,originalStep*preset.stepFactor);
   actor.range=Math.max(1,Math.min(originalRange,preset.rangeCap));
   actor.streamSkill=preset;assigned.push(preset.name);
  });
  return assigned;
 }
 function requiredInterval(actor,slowdown=1){
  const base=Number(actor?.step);const factor=Number(slowdown);
  return Math.max(.08,(Number.isFinite(base)&&base>0?base:.195)*(Number.isFinite(factor)&&factor>0?factor:1));
 }
 function canMove(actor,now,slowdown=1){
  if(!actor)return false;
  return Number.isFinite(now)&&now+1e-8 >= (Number(actor.streamMoveAvailableAt)||0);
 }
 function recordMove(actor,now,slowdown=1){
  if(!actor||!Number.isFinite(now))return false;
  const next=now+requiredInterval(actor,slowdown);
  actor.streamMoveAvailableAt=Math.max(Number(actor.streamMoveAvailableAt)||0,next);
  return true;
 }
 return Object.freeze({PROFILES,shuffledProfiles,applyProfiles,requiredInterval,canMove,recordMove});
});

;

/* --- stream-hero-bonus.js --- */
/* VYRON BOOM STREAM 1.9.0 — Herói 25% superior em atributos comparáveis.
 * Apenas o herói bot da campanha (id 0); nunca modifica os inimigos, nem
 * concede escudos/vidas grátis ou habilidades especiais exclusivas de chefão.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStreamHeroBonus=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const FACTOR=1.25;
 function bestBoss(regions,types){
  const entries=Array.isArray(regions)&&regions.length?regions:[];
  if(!entries.length)throw Error('Regiões dos chefões não disponíveis');
  const fast=entries.map(b=>Number(b.step)).filter(x=>Number.isFinite(x)&&x>0);
  const blast=entries.map(b=>Number(b.range)+(Number(types?.[b.style]?.rangeBonus)||0));
  return Object.freeze({minStep:Math.min(...fast),maxBlast:Math.max(...blast),maxBombs:3,vision:8});
 }
 // Atributos discretos arredondam PARA CIMA para assegurar pelo menos 25%.
 // Velocidade é taxa de movimento (1/step), não segundos entre passos.
 function stats(regions,types){
  const boss=bestBoss(regions,types);
  return Object.freeze({factor:FACTOR,step:boss.minStep/FACTOR,
    range:Math.ceil(boss.maxBlast*FACTOR),limit:Math.ceil(boss.maxBombs*FACTOR),
    vision:Math.ceil(boss.vision*FACTOR),reactionFactor:1/FACTOR,
    cooldownFactor:1/FACTOR,attackFactor:FACTOR,boss});
 }
 function apply(hero,{regions,types}={}){
  if(!hero||hero.id!==0||hero.boss)return false;
  const target=stats(regions,types);
  hero.streamHero=true;
  hero.step=Math.min(Number(hero.step)>0?hero.step:target.step,target.step);
  hero.range=Math.max(Number(hero.range)||1,target.range);
  hero.limit=Math.max(Number(hero.limit)||1,target.limit);
  hero.aiTier='hard';
  hero.aiWait=Math.min(Math.max(0,Number(hero.aiWait)||0),hero.step);
  hero.aiNextBombTime=Math.min(Number(hero.aiNextBombTime)||.85,.85);
  hero.streamSkill=Object.freeze({name:'Herói +25%',vision:target.vision,
    attackFactor:1,reactionFactor:target.reactionFactor,cooldownFactor:target.cooldownFactor});
  // Escudo adquirido permanece; nenhuma vida ou proteção é criada.
  return target;
 }
 return Object.freeze({FACTOR,bestBoss,stats,apply});
});

;

/* --- stream-boss-balance.js --- */
/* VYRON BOOM STREAM 1.10.0 — chefões acessíveis com progressão de ajuda.
 * Apenas campanha automática da edição Stream. Não altera a Arena, os
 * chefões do multiplayer nem dá escudo/vida extra ao herói.
 */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStreamBossBalance=api;})(typeof window!=='undefined'?window:null,function(){
 'use strict';
 const BASE_HP=Object.freeze([2,2,2,3,3,4]);
 function profile(stage,attempt=1){
  if(!stage?.bossActive)return null;
  const region=Math.max(0,Math.min(5,Math.floor(Number(stage.region)||0)));
  const tries=Math.max(1,Math.floor(Number(attempt)||1));
  const tier=tries>=6?2:tries>=3?1:0;
  const hp=Math.max(1,BASE_HP[region]-tier);
  return Object.freeze({region,attempt:tries,tier,hp,
   minions:tries>=3?1:2,
   // Nenhum chefão ganha atributos. Reações e perseguição desaceleram.
   stepFactor:1.45+(.12*tier),
   attackIntervalFactor:1.85+(.20*tier),
   rangeReduction:1+(tries>=6?1:0),
   bombLimit:2,
   attackChance:.32-(.05*tier),
   flankChance:.20-(.04*tier),
   pursuitChance:.53-(.08*tier),
   firstBombAt:5.6+(1.2*tier),
   firstSpecialAt:7+(1.0*tier)
  });
 }
 function apply(boss,stage,attempt=1){
  if(!boss?.boss)return null;
  const p=profile(stage,attempt);if(!p)return null;
  boss.hp=p.hp;boss.maxHp=p.hp;
  boss.step=Math.max(Number(boss.step)||Number(stage.step),Number(stage.step)*p.stepFactor);
  boss.range=Math.max(1,(Number(stage.range)||2)-p.rangeReduction);
  boss.limit=Math.min(Math.max(1,Number(boss.limit)||3),p.bombLimit);
  boss.bossAttack=(Number(stage.attack)||4)*p.attackIntervalFactor;
  boss.nextBossAttack=p.firstSpecialAt;
  boss.aiWait=Math.max(Number(boss.aiWait)||0,.35);
  boss.aiNextBombTime=p.firstBombAt;
  boss.streamBossTuning=p;
  return p;
 }
 function minions(stage,attempt=1){return profile(stage,attempt)?.minions??0;}
 return Object.freeze({BASE_HP,profile,apply,minions});
});

;

/* --- game.js --- */
/* VYRON Boom Arena — original, dependency-free HTML5 arcade game. */
(() => {
  'use strict';
  let COLS=25, ROWS=17; const T=48; let W=COLS*T,H=ROWS*T;
  const APPEARANCE = window.BoomArenaCosmetics;
  const RULES = window.BoomArenaRules;
  const BOMBS = window.BoomArenaBombStyles;
  const SHIELD = window.BoomArenaShieldBalance;
  const STORY = window.BoomArenaStory;
  const STORY_COOP = window.BoomArenaStoryCoop;
  const BOSS_ART=window.BoomArenaStoryBossArt;
  const SIDE_ART=window.BoomArenaSideArt;
  const HERO_V3=window.BoomArenaHeroV3;
  const MOUNT_ART=window.BoomArenaMountArt;
  const CATALOG=window.BoomArenaShopCatalog;
  const STREAM=window.BoomArenaStreamDirector;
  const STREAM_STONES=window.BoomArenaStreamStones;
  const STREAM_BALANCE=window.BoomArenaStreamBalance;
  const STREAM_HERO=window.BoomArenaStreamHeroBonus;
  const STREAM_BOSS=window.BoomArenaStreamBossBalance;
  const streamMode=window.BOOM_STREAM_EDITION===true;
  // TikTok (VYRON Estúdio): quem escreve "jogar" no chat vira um personagem e joga sozinho (IA) em mapas gigantes.
  // Esta parte cuida das regras; a apresentação (câmera, nomes, placar) fica em tiktok-mode.js (window.BoomTikTok).
  const tiktokMode=window.BOOM_TIKTOK_EDITION===true;
  const TTK=()=>window.BoomTikTok||null;
  let ttRoundNo=0,ttMapOrder=[],ttNextCheck=0,ttBridgeOut=null;
  let streamDirector=null,streamRound=null,streamShowUntil=0,streamPaused=false,streamPauseStarted=0,streamFocusId=0,streamFocusAt=0,streamRoundTimeLimit=150,streamResult=null;
  const ABILITIES = window.BoomArenaAbilities;
  const COLLAPSE = window.BoomArenaCollapse;
  const CHAOS = window.BoomArenaChaosExtreme;
  const OBJECTIVES = window.BoomArenaObjectives;
  const DEATH=window.BoomArenaDeathRecap;
  const SPECIES = ['hamster','rabbit','fox','cat','mascot'];
  const SKIN_COLORS = {mint:'#8af1d0',sunset:'#ffa58b',galaxy:'#b59eff',gold:'#ffe174'};
  let roundKills=0;
  const $ = (id) => document.getElementById(id);
  const canvas = $('gameCanvas'), ctx = canvas.getContext('2d', {alpha:false});
  const SPRITES = window.BoomArenaSprites;
  const FX = window.BoomArenaFX.create();
  const PERF=window.BoomArenaPerformance?.create();
  const REMIX=window.BoomArenaRemix;
  const BOT_AI = window.BoomArenaBotAI;
  const VISUALS = window.BoomArenaVisuals;
  const MOTION = window.BoomArenaPlayerMotion;
  const PLAYER_ART = window.BoomArenaPlayerArt;
  const FLAME_TIMING=window.BoomArenaFlameTiming;
  const BLAST=window.BoomArenaBlastRules;
  const BOT_STAMINA=window.BoomArenaBotStamina;
  const BOT_TACTICS=window.BoomArenaBotTactics;
  const BOT_DUEL=window.BoomArenaBotDuel;
  const GIMMICKS=window.BoomArenaGimmicks;
  const MASCOTS=window.BoomArenaMascots;
  const CHARACTER_ANIM = window.BoomArenaCharacterAnimation?.create();
  let visualMatchId=null,visualEventSeq=0;
  let startArrowUntil=0,arrivalHalo=null,deathCardUntil=0,lastDeathReport=null;
  const nowSeconds=()=>performance.now()/1000;
  function beginLocalIntro(){startArrowUntil=nowSeconds()+4;arrivalHalo=null;resetDeathReport();}
  function markArrival(x,y){arrivalHalo={x,y,started:nowSeconds(),until:nowSeconds()+3};}
  function hideDeathCard(){const card=$('deathSnapshot');if(card)card.hidden=true;deathCardUntil=0;}
  function resetDeathReport(){
    hideDeathCard();lastDeathReport=null;
    const result=$('defeatRecap');if(result)result.hidden=true;
    for(const id of ['deathSnapshotImage','defeatRecapImage']){const img=$(id);if(img)img.removeAttribute('src');}
  }
  function fallbackDeathImage(actor){
    const temp=document.createElement('canvas');temp.width=480;temp.height=288;
    const c=temp.getContext('2d');if(!c)return '';
    const bg=c.createLinearGradient(0,0,0,288);bg.addColorStop(0,'#183c54');bg.addColorStop(1,'#081b2b');
    c.fillStyle=bg;c.fillRect(0,0,480,288);
    c.fillStyle='#e7c17a';c.fillRect(0,243,480,6);
    const emoji=({hamster:'🐹',rabbit:'🐰',fox:'🦊',cat:'🐱',mascot:'🐾'})[actor?.animal]||'🐾';
    c.textAlign='center';c.font='86px sans-serif';c.fillText(emoji,240,170);
    c.font='bold 22px sans-serif';c.fillStyle='#fff3da';c.fillText('ÚLTIMO INSTANTE',240,222);
    return temp.toDataURL('image/png');
  }
  function captureDeathImage(actor){
    // An empty/unavailable game frame must never suppress the elimination report.
    try{
      if(!canvas.width||!canvas.height||!camera.initialized)throw Error('sem quadro válido');
      const temp=document.createElement('canvas');temp.width=480;temp.height=288;
      const scaleX=canvas.width/W,scaleY=canvas.height/H;
      const focusX=(((actor?.visualX??actor?.x??0)+.5)*T-camera.x)*camera.zoom*scaleX;
      const focusY=(((actor?.visualY??actor?.y??0)+.5)*T-camera.y)*camera.zoom*scaleY;
      const cw=Math.min(canvas.width,Math.max(115,250*scaleX));
      const ch=Math.min(canvas.height,cw*288/480);
      const sx=Math.max(0,Math.min(canvas.width-cw,focusX-cw/2));
      const sy=Math.max(0,Math.min(canvas.height-ch,focusY-ch/2));
      const c=temp.getContext('2d');if(!c)throw Error('contexto indisponível');
      c.drawImage(canvas,sx,sy,cw,ch,0,0,480,288);
      const url=temp.toDataURL('image/jpeg',.82);
      if(!url.startsWith('data:image/'))throw Error('captura inválida');
      return url;
    }catch(_){return fallbackDeathImage(actor);}
  }
  function showDeathCard(actor,cause={kind:'unknown'}){
    // No cooperativo local, a queda do P1 pode atualizar o registro anterior do P2.
    if(lastDeathReport&&!(actor?.id===0&&lastDeathReport.actorId===1))return lastDeathReport;
    const reason=DEATH.describe(cause),image=captureDeathImage(actor);
    lastDeathReport={image,reason,actorId:actor?.id??null};
    const card=$('deathSnapshot'),img=$('deathSnapshotImage');
    if(img&&image)img.src=image;
    const label=$('deathSnapshotReason');if(label)label.textContent=reason.title;
    const detail=$('deathSnapshotDetail');if(detail)detail.textContent=reason.description;
    if(card){card.hidden=false;deathCardUntil=nowSeconds()+4.2;}
    return lastDeathReport;
  }
  function showResultDeathReport(){
    const report=$('defeatRecap');if(!report)return;
    report.hidden=!lastDeathReport;
    if(!lastDeathReport)return;
    hideDeathCard();
    const image=$('defeatRecapImage');if(image&&lastDeathReport.image)image.src=lastDeathReport.image;
    const title=$('defeatRecapTitle');if(title)title.textContent=lastDeathReport.reason.title;
    const detail=$('defeatRecapDetail');if(detail)detail.textContent=lastDeathReport.reason.description;
    // Em telas baixas o cartão podia ficar fora da área visível, parecendo ausente.
    requestAnimationFrame(()=>{if(!report.hidden)report.scrollIntoView({block:'nearest',inline:'nearest'});});
  }
  let threatCache=new Map(),threatCacheAt=-100,lastDangerLabel="",lastSoundAt={};
  const viewButton=$('viewModeBtn');
  const camera={x:0,y:0,zoom:1,initialized:false};let cameraMode='auto';
  const ui = {timer:$('timerValue'), alive:$('aliveValue'), score:$('scoreValue'), round:$('roundValue'), wins:$('winsValue'), record:$('recordValue'),overlay:$('overlay'),title:$('overlayTitle'),kicker:$('overlayKicker'),desc:$('overlayDesc'),config:$('configuration'),foot:$('overlayFoot'),action:$('mainAction'),toast:$('toast'),sound:$('soundBtn'),pause:$('pauseBtn')};
  const PALETTES = {
    forest:{floor:'#234e52',floor2:'#28575a',line:'#336568',wall:'#668f91',wallTop:'#8bb3a7',crate:'#a46e54',crateLight:'#e0a06e',leaf:'#75d3ad',tint:'#7bdac4'},
    desert:{floor:'#8c614c',floor2:'#936650',line:'#aa745a',wall:'#a87867',wallTop:'#d7a88a',crate:'#865e4b',crateLight:'#e2ae75',leaf:'#ffe1a0',tint:'#ffbf80'},
    frost:{floor:'#2c617d',floor2:'#316984',line:'#4b88a2',wall:'#779db2',wallTop:'#c1e6e5',crate:'#8b7883',crateLight:'#d9c2b5',leaf:'#bdeaff',tint:'#95eaff'},
    volcano:{floor:'#322e3a',floor2:'#45333d',line:'#70474b',wall:'#725965',wallTop:'#ab8691',crate:'#7b5750',crateLight:'#f0a56c',leaf:'#ff915d',tint:'#ff8c6b'},
    ruins:{floor:'#465a50',floor2:'#4d6354',line:'#7b8b69',wall:'#778577',wallTop:'#c1c5a4',crate:'#8f7761',crateLight:'#dfb993',leaf:'#c5e6a2',tint:'#d7e7aa'},
    neon:{floor:'#252844',floor2:'#2d2b4d',line:'#5c4a8e',wall:'#5b5b88',wallTop:'#8f89bc',crate:'#765674',crateLight:'#e3a4e1',leaf:'#6df7e1',tint:'#af9dff'},
    amazonia:{floor:'#1a5350',floor2:'#21645b',line:'#3b8772',wall:'#567f6d',wallTop:'#91cda2',crate:'#775943',crateLight:'#c69863',leaf:'#8ae8ad',tint:'#80ecbb'},
    caatinga:{floor:'#ac8656',floor2:'#b58e60',line:'#d9b882',wall:'#997b5c',wallTop:'#d5b38c',crate:'#8a6745',crateLight:'#dfac73',leaf:'#c8d178',tint:'#ffe0a4'},
    cerrado:{floor:'#756f42',floor2:'#827949',line:'#b0a45f',wall:'#8c8152',wallTop:'#c8b875',crate:'#94664c',crateLight:'#d5a46d',leaf:'#b9db7a',tint:'#e0e89c'},
    pantanal:{floor:'#39665b',floor2:'#457b6b',line:'#74aa8f',wall:'#648c7e',wallTop:'#a9d1b3',crate:'#765e49',crateLight:'#d2a87e',leaf:'#b5f1bf',tint:'#8fe4da'},
    mataatlantica:{floor:'#244e41',floor2:'#2c604d',line:'#4c8963',wall:'#55806b',wallTop:'#9abf91',crate:'#84644e',crateLight:'#dba17a',leaf:'#b0ed85',tint:'#94e2b4'},
    pampas:{floor:'#658a62',floor2:'#73976c',line:'#9dc69c',wall:'#86a07f',wallTop:'#c0d6ae',crate:'#9b795d',crateLight:'#e7b78a',leaf:'#d4ecc0',tint:'#a5e2c1'},
    chaos:{floor:'#25192f',floor2:'#322042',line:'#6e3f6b',wall:'#5a4a71',wallTop:'#ab79aa',crate:'#7b4c4d',crateLight:'#f0a467',leaf:'#ff68a8',tint:'#8ec8ff'}
  };
  const STORY_PALETTES={
    beach:{floor:'#317f92',floor2:'#388b9c',line:'#91d8dc',wall:'#b5c6b5',wallTop:'#e4dbc2',crate:'#ae7953',crateLight:'#f8c48b',leaf:'#f6f3a3',tint:'#92eff0'},
    mangrove:{floor:'#375f52',floor2:'#3e6b59',line:'#67988a',wall:'#507764',wallTop:'#8fb6a0',crate:'#805f48',crateLight:'#cba16f',leaf:'#9bdd89',tint:'#6de2b8'},
    canyon:{floor:'#885c50',floor2:'#94685a',line:'#c18d68',wall:'#8b6660',wallTop:'#c19f89',crate:'#79514a',crateLight:'#e0a475',leaf:'#eacb88',tint:'#fabf86'},
    desert:{floor:'#b48862',floor2:'#c49b76',line:'#ddbc85',wall:'#a18769',wallTop:'#dacba4',crate:'#906957',crateLight:'#f2c088',leaf:'#ffe9b8',tint:'#ffd895'},
    mountain:{floor:'#527b92',floor2:'#5c859b',line:'#9bc8d9',wall:'#829eae',wallTop:'#d4f1f4',crate:'#777987',crateLight:'#c8d6dc',leaf:'#c5edff',tint:'#95ebff'},
    volcano:{floor:'#483340',floor2:'#563840',line:'#ac5351',wall:'#6a535c',wallTop:'#ac8793',crate:'#785451',crateLight:'#eead74',leaf:'#ff945f',tint:'#ff9765'}
  };
  let STARTS = RULES.SPAWNS;
  let arenaSize='medium',arenaLayout='classic',customMap=null;
  function setArenaDimensions(size='medium',cols=null,rows=null){
    arenaSize=RULES.normalizeSize(size);const s=RULES.ARENA_SIZES[arenaSize];
    COLS=Number.isInteger(cols)&&cols===s.cols?cols:s.cols;ROWS=Number.isInteger(rows)&&rows===s.rows?rows:s.rows;
    STARTS=RULES.spawnsFor(arenaSize);W=COLS*T;H=ROWS*T;
    canvas.style.aspectRatio=`${COLS}/${ROWS}`;canvas.setAttribute('aria-label',`Arena ${COLS} por ${ROWS} quadrados`);
    floorCache=null;floorCacheMap='';camera.initialized=false;configureCanvas();
  }
  function matchDurationFor(size){return size==='small'?150:size==='large'?240:size==='chaos'?300:180;}
  function ensureChaosPreset(notify=false){
    if(storyMode||mapName!=='chaos')return false;
    let changed=false;
    customMap=null;
    if(arenaSize!=='chaos'){setArenaDimensions('chaos');changed=true;}
    if(arenaLayout!=='chaos'){arenaLayout='chaos';changed=true;}
    const sizeSelect=$('soloSize'),layoutSelect=$('soloLayout');
    if(sizeSelect)sizeSelect.value='chaos';
    if(layoutSelect)layoutSelect.value='chaos';
    if(changed&&notify)message('☢️ Mapa Caos Total: arena colossal 45 × 31 pronta para destruição!',2.6);
    return changed;
  }
  const COLORS = ['#ffda91','#f5a0a0','#9dd2fe','#bfa6ff','#a1ebbc','#ffc38b','#e5a8e2'];
  const NAMES = ['Você','Pipoca','Nuvem','Tico','Mimi','Foguinho','Bolota','Estrela'];
  const DIRS = [[1,0],[-1,0],[0,1],[0,-1]];
  const POWER_TYPES = RULES.POWER_TYPES;
  const KEY_DIR = {ArrowUp:'up',ArrowDown:'down',ArrowLeft:'left',ArrowRight:'right',KeyW:'up',KeyS:'down',KeyA:'left',KeyD:'right'};
  const DIR_VEC = {up:[0,-1],down:[0,1],left:[-1,0],right:[1,0]};
  let difficulty = 'normal', mapName = 'forest', soloMode='ffa', matchMode='ffa', phase = 'menu', world = null;
  let soloExtreme=false;
  let storyMode=false,storyStage=0,storyWon=false,storyPlayers=1,storyCarry=null;
  // Uma única camada de chão pré-renderizada; evita centenas de desenhos por frame.
  let floorCache=null,floorCacheMap='';
  let graphicsQuality = 'auto';
  let focusArena=false,focusPreference=false;
  let remixEnabled=false;try{remixEnabled=localStorage.getItem('vyron-boom-remix')==='on';}catch(_){}
  try{focusPreference=localStorage.getItem('vyron-boom-focus')==='on';}catch(_){}
  try {graphicsQuality=['auto','high','low'].includes(localStorage.getItem('vyron-boom-graphics'))?localStorage.getItem('vyron-boom-graphics'):'auto';}catch(_){}
  function economical(){return graphicsQuality==='low'||graphicsQuality==='auto'&&(matchMedia('(max-width:680px)').matches||matchMedia('(prefers-reduced-motion: reduce)').matches||navigator.hardwareConcurrency<=4);}
  FX.setQuality(graphicsQuality);
  PERF?.configure(graphicsQuality,economical());
  let onlineMode = false, onlinePlayerId = null, spectatorTargetId=null;
  let round = 1, points = 0, wins = 0, record = 0, soundEnabled = true, audio = null;
  const shieldStorage=(()=>{try{return localStorage;}catch(_){return {getItem:()=>null,setItem:()=>{}};}})();
  let shieldCareer=SHIELD.load(shieldStorage);
  if(!shieldCareer.played){const old=APPEARANCE.getProfile();if(old?.played)shieldCareer=SHIELD.normalize({played:old.played,wins:old.wins});}
  let shieldMatchSaved=false;
  let musicVolume=.35,sfxVolume=.80,musicTimer=null,nextMusicNote=0,musicNoteIndex=0,musicGain=null;
  const MUSIC=window.BoomArenaMusic?.create();
  try{soundEnabled=localStorage.getItem('vyron-boom-sound')!=='off';musicVolume=Math.max(0,Math.min(1,Number(localStorage.getItem('vyron-boom-music-volume')??(streamMode?.18:.35))));sfxVolume=Math.max(0,Math.min(1,Number(localStorage.getItem('vyron-boom-sfx-volume')??(streamMode?.95:.8))));}catch(_){}
  let queuedTurn=null,queuedTurnUntil=0,lastMoveDirection=null;
  let held = [], held2=[], touchDir = null, touchDir2=null, assistTurns = true, lastStatsText = '', currentToastUntil = 0, nextBombId = 1, shake = 0, lastFrame = 0, lastRenderTime = 0;
  const fnum = (value) => new Intl.NumberFormat('pt-BR').format(value);
  try {assistTurns=localStorage.getItem('vyron-boom-assist-turns')!=='off';}catch(_){}
  function orderedDirections(){return [...new Set([touchDir,...held.slice().reverse()].filter(Boolean))];}
  function canTravel(c,dir){
    if(!world||!c||!DIR_VEC[dir])return false;
    const [dx,dy]=DIR_VEC[dir],x=c.x+dx,y=c.y+dy;
    if(!floorTile(x,y))return false;
    const b=tileBomb(x,y);
    return !b||(c.kick&&canSlideBomb(b,x+dx,y+dy));
  }
  function rememberTurn(dir){if(DIR_VEC[dir]){queuedTurn=dir;queuedTurnUntil=nowSeconds()+.66;}}
  function movementIntent(){
    const me=onlineMode?world?.characters.find(c=>c.netId===onlinePlayerId):world?.characters?.[0];
    const directions=orderedDirections();
    if(!assistTurns){queuedTurn=null;return directions[0]||null;}
    const recent=queuedTurn&&nowSeconds()<queuedTurnUntil?queuedTurn:null;
    if(recent&&canTravel(me,recent)){lastMoveDirection=recent;queuedTurn=null;return recent;}
    const secondary=directions.filter(d=>d!==recent);
    if(lastMoveDirection&&(secondary.includes(lastMoveDirection)||(recent&&directions.length>0))&&canTravel(me,lastMoveDirection))return lastMoveDirection;
    const selected=MOTION.pickDirection(secondary,dir=>canTravel(me,dir),true);
    if(selected&&canTravel(me,selected)){lastMoveDirection=selected;return selected;}
    if(recent&&directions.length>0&&lastMoveDirection&&canTravel(me,lastMoveDirection))return lastMoveDirection;
    return selected||null;
  }
  function movementIntent2(){
    if(!storyMode||storyPlayers!==2)return null;
    // Um segundo conjunto de controles independente: setas no teclado e direcional P2 na tela.
    const ally=world?.characters?.[1];
    if(!ally?.alive)return null;
    const directions=[...new Set([touchDir2,...held2.slice().reverse()].filter(Boolean))];
    return MOTION.pickDirection(directions,dir=>canTravel(ally,dir),true)||null;
  }
  function syncOnlineMovement(){if(phase==='online-playing'){const dir=movementIntent();window.BoomArenaNetwork?.setDirection(dir,queuedTurn&&nowSeconds()<queuedTurnUntil?queuedTurn:null);}}
  try {wins = Number(localStorage.getItem('vyron-boom-wins')) || 0;record = Number(localStorage.getItem('vyron-boom-record')) || 0;} catch(_){}

  function rr(x,y,w,h,r=8) {
    r=Math.min(r,w/2,h/2); ctx.beginPath(); ctx.moveTo(x+r,y);ctx.arcTo(x+w,y,x+w,y+h,r);ctx.arcTo(x+w,y+h,x,y+h,r);ctx.arcTo(x,y+h,x,y,r);ctx.arcTo(x,y,x+w,y,r);ctx.closePath();
  }
  function fillRound(x,y,w,h,r,c){ctx.fillStyle=c;rr(x,y,w,h,r);ctx.fill();}
  function circle(x,y,r,c){ctx.beginPath();ctx.arc(x,y,r,0,Math.PI*2);ctx.fillStyle=c;ctx.fill();}
  function rand(a,b){return a+Math.random()*(b-a);}
  function key(x,y){return x+','+y;}
  function inBounds(x,y){return x>=0&&x<COLS&&y>=0&&y<ROWS;}
  function floorTile(x,y){return inBounds(x,y)&&world.tiles[y][x]===0;}
  function tileBomb(x,y){return world.bombs.find(b=>b.x===x&&b.y===y);}
  function isStorm(x,y,ring=null){return ring===null?world.tiles[y]?.[x]===5:COLLAPSE.zoneContains(world,x,y,ring);}
  function makeWorld(){
    const base=RULES.makeArena(Math.random,{dynamic:true,map:mapName,size:arenaSize,layout:arenaLayout,customTiles:customMap?.size===arenaSize?customMap.tiles:null});
    const stage=storyMode?STORY.bossFor(storyStage):null;
    const special=storyMode?STORY.generateArena(storyStage,base,Math.random,storyPlayers):null;
    const {tiles,hiddenItems,portals}=special||base;
    const bossProfile=streamMode&&storyMode&&stage.bossActive?STREAM_BOSS?.profile(stage,streamRound?.attempt||1):null;
    const baseStarts=special?.starts||STARTS;
    // Diminuir os acompanhantes do chefão sem mover o chefe de sua arena.
    // O último spawn continua reservado ao chefão, mesmo após várias derrotas.
    const starts=bossProfile?[baseStarts[0],...baseStarts.slice(1,1+bossProfile.minions),baseStarts.at(-1)]:baseStarts;
    // STREAM: grade clássica do Bomberman (pilares pares x pares), com
    // remoção aleatória de 25% antes da rodada; não afeta o PvP original.
    const stoneResult=streamMode?STREAM_STONES?.applyClassicStones(tiles,{
      starts,portals,skull:special?.skull||null,hiddenItems,
      scenery:special?.scenery||null,random:Math.random,ratio:.25
    }):null;
    // A paisagem da História depende das pedras; regenerar em novas rodadas.
    if(streamMode){floorCache=null;floorCacheMap='';}
    const gimmicks=GIMMICKS.create(tiles,mapName,starts,portals);
    const humanCount=streamMode?(storyMode?1:0):(storyMode?storyPlayers:1);
    const extreme=(!storyMode&&!onlineMode)&&CHAOS.enabled(mapName,arenaSize,soloMode,soloExtreme);
    const bots = storyMode?(bossProfile?bossProfile.minions+1:stage.totalEnemies):streamMode?(tiktokMode?ttBotCount():6):extreme?11:soloMode==='team4'?7:soloMode==='team2'?3:{easy:2,normal:4,hard:6}[difficulty];
    matchMode=soloMode;
    const appearance=APPEARANCE.getSelection();
    const characters = Array.from({length:humanCount+bots}, (_,i)=>({
      id:i,team:storyMode&&storyPlayers===2?(i<2?0:i):RULES.teamOf(i,soloMode),name:i===0?APPEARANCE.getProfile().name:storyMode&&i===1&&storyPlayers===2?'Parceiro 2':(NAMES[i]||`Bot ${i}`),color:COLORS[i%COLORS.length],animal:i===0?appearance.animal:storyMode&&i===1&&storyPlayers===2?'rabbit':SPECIES[i%4],skin:i===0?appearance.skin:storyMode&&i===1&&storyPlayers===2?'mint':'classic',accessory:i===0?appearance.accessory:'none',mascotParts:i===0?appearance.mascotParts:MASCOTS.normalize(),trail:i===0?appearance.trail:'normal',mount:i===0?appearance.mount:'none',x:starts[i][0],y:starts[i][1],visualX:starts[i][0],visualY:starts[i][1],
      alive:true,shield:0,moves:0,range:2,limit:1,bombStyles:['classic'],bombStyle:'classic',kick:false,dash:false,remote:false,dashLast:-100,portalLast:-100,step:i<humanCount?.185:(storyMode?STORY_COOP.botStep(stage.botDifficulty):(difficulty==='hard'?.195:.235)),lastMove:-1,
      invulnerableUntil:4.0,tiePriority:Math.random(),eliminatedAt:null,kills:0,score:0,aiWait:rand(0,.3),prev:null,drawJitter:Math.random()*10,facing:'down',walkUntil:0,moveFromX:starts[i][0],moveFromY:starts[i][1],moveStart:-100,moveDuration:.15,aiGoal:'explorar',aiPlan:null,aiStuck:0,aiOpponentState:null,aiStance:'balanced',aiThreatDelay:null,aiNextBombTime:0
    }));
    if(storyMode){
      for(let i=humanCount;i<characters.length;i++){
        Object.assign(characters[i],{name:`Bot ${i} · ${stage.botDifficulty==='easy'?'iniciante':stage.botDifficulty==='normal'?'normal':'difícil'}`,aiTier:stage.botDifficulty,aiNextBombTime:3.4+i*.65});
      }
      if(stage.bossActive){
        const enemy=characters[characters.length-1];
        Object.assign(enemy,{boss:true,name:stage.boss,monster:stage.monster,animal:stage.animal,skin:stage.skin,hp:stage.hp,maxHp:stage.hp,range:stage.range,limit:3,step:streamMode?stage.step:Math.max(stage.step,STORY_COOP.botStep('hard',true)),aiTier:'hard',bombStyles:['classic',stage.style],bombStyle:stage.style,bossAttack:stage.attack,nextBossAttack:4.5,shield:0});
      }
      for(let i=0;i<humanCount;i++){
        characters[i].range=3;characters[i].limit=2;
        if(storyCarry)STORY_COOP.applyCarry(characters[i],storyCarry[i]);
      }
    }
    if(extreme)for(const c of characters)CHAOS.applyPlayer(c);
    for(let i=humanCount;i<characters.length;i++)characters[i].aiRole=OBJECTIVES.roleFor(i-1);
    if(!onlineMode&&!streamMode)SHIELD.apply(characters[0],SHIELD.plan(shieldCareer));
    if(streamMode&&streamDirector){
      const outfits=STREAM.costumes(characters.length,Math.random,(streamRound?.mapIndex||streamRound?.chapter||0)+streamDirector.cycle);
      characters.forEach((c,i)=>{
        Object.assign(c,outfits[i],{name:c.boss?c.name:outfits[i].name,aiTier:storyMode?(i===0?'hard':c.aiTier||stage.botDifficulty):'hard',aiWait:.4+i*.14,aiNextBombTime:2.2+i*.4,aiRole:OBJECTIVES.roleFor(i)});
        // Chefões Stream recuperam velocidade, reação e frequência de ataque da 5.4.
        if(c.boss){c.step=stage.step;c.aiWait=.12;c.aiNextBombTime=1.1;STREAM_BOSS?.apply(c,stage,streamRound?.attempt||1);}
      });
      // Distribui seis estilos de habilidades já existentes, sem bônus:
      // os atributos diminuídos variam por personagem e por partida.
      STREAM_BALANCE?.applyProfiles(characters,{story:storyMode,random:Math.random});
      for(const c of characters){c.streamDriven=true;c.streamMoveAvailableAt=0;}
      if(storyMode){
        const hero=characters[0];
        hero.name='VYRON · '+outfits[0].name;
        // A vantagem é constante desde a primeira tentativa, contra o MELHOR
        // dos seis chefões (inclui bônus de alcance de sua bomba especial).
        // Nenhum escudo grátis: a regra de morte com uma bomba continua valendo.
        STREAM_HERO?.apply(hero,{regions:STORY.REGIONS,types:BOMBS.TYPES});
      }else for(const c of characters){c.limit=1;c.shield=0;}
      if(tiktokMode)for(const c of characters){c.ttBot=true;c.name='🤖 '+c.name;}
    }
    const items=new Map();
    if(storyMode&&special?.skull)items.set(key(special.skull.x,special.skull.y),special.skull.type||'skull');
    const output={tiles,portals,gimmicks,streamStoneCount:stoneResult?.removed||0,characters,bombs:[],flames:[],items,hiddenItems,particles:[],crateGhosts:[],time:0,remaining:storyMode?180:matchDurationFor(arenaSize),stormRing:0,stormDrops:[],nextStormDrop:0,overtime:0,stormMode:COLLAPSE.pickMode(Math.random),stormAxis:Math.random()<.5?0:1,stormSeed:Math.floor(Math.random()*2147483647),seed:Math.random()*20,lastAlive:characters.length,storyRegion:stage?.region,storyPath:special?.route||[],storyScenery:special?.scenery||null};
    CHAOS.init(output,extreme);OBJECTIVES.init(output,extreme);return output;
  }
  function preview(){ensureChaosPreset(false);resetDeathReport();CHARACTER_ANIM?.clear();world=makeWorld();FX.reset();threatCache=new Map();threatCacheAt=-100;camera.initialized=false;updateHud();}
  function updateHud(){
    if(!world)return;
    const t=Math.ceil(Math.max(0,world.remaining)),min=Math.floor(t/60),sec=t%60;
    ui.timer.textContent=storyMode?'∞':world.remaining<=0?'+'+String(Math.floor((world.overtime||0)/60)).padStart(2,'0')+':'+String(Math.floor((world.overtime||0)%60)).padStart(2,'0'):String(min).padStart(2,'0')+':'+String(sec).padStart(2,'0');
    const living=world.characters.filter(c=>c.alive);
    const myChar=onlineMode?world.characters.find(c=>c.netId===onlinePlayerId):world.characters[0];
    const friendly=((matchMode!=='ffa'||storyMode&&storyPlayers===2)&&myChar)?living.filter(c=>c.team===myChar.team).length:null;
    ui.alive.textContent=(onlineMode&&phase==='online-lobby')?'—':(friendly===null?living.length+' / '+world.characters.length:`${friendly} aliados · ${living.length} vivos`);
    const me=onlineMode?world.characters.find(c=>c.netId===onlinePlayerId):null;
    const help=$('shieldHelpStatus');if(help&&onlineMode&&me)help.textContent=`🛡 ${me.shieldTier||'online'} · ${me.shield||0} CARGA(S)`;
    ui.score.textContent=fnum(onlineMode?(me?.score||0):points);ui.round.textContent=onlineMode?(storyMode?`${storyStage+1}/${STORY.CHAPTERS.length}`:matchMode==='ffa'?'ONLINE':'EQUIPES'):storyMode?`${storyStage+1}/${STORY.CHAPTERS.length}`:round+'/3';ui.wins.textContent=fnum(wins);ui.record.textContent=fnum(record);
    const chaosRadar=$('chaosRadar');
    if(chaosRadar){
      const ongoing=world.chaosExtreme&&['playing','spectating','online-playing','online-spectating'].includes(phase);
      chaosRadar.hidden=!ongoing;
      if(ongoing){
        const active=(world.chaosHazards||[]).find(h=>h.end>world.time&&h.impact>world.time);
        const live=(world.chaosHazards||[]).find(h=>h.end>world.time&&h.impact<=world.time);
        const spec=active||live;
        const label=spec?CHAOS.EVENTS?.[spec.kind]?.label||'EVENTO':CHAOS.EVENTS?.[CHAOS.nextKind((world.chaosWave||0)+1)]?.label||'EVENTO';
        const secs=spec?Math.ceil(Math.max(0,(active?spec.impact:spec.end)-world.time)):Math.ceil(Math.max(0,(world.nextChaosWave||12)-world.time));
        chaosRadar.textContent=spec?(active?`⚠ ${label} · impacto em ${secs}s`:`⚡ ${label} · zona ativa por ${secs}s`):`☢️ Próximo evento: ${label} · ${secs}s`;
      }
    }
    const mission=$('objectiveRadar');
    if(mission){
      const playing=world.objectivesEnabled&&['playing','spectating','online-playing','online-spectating'].includes(phase);
      mission.hidden=!playing;
      if(playing){
        const o=world.objective,hero=onlineMode?world.characters.find(c=>c.netId===onlinePlayerId):world.characters[0];
        const captured=world.objectiveLastCapture;
        if(o){
          const distance=hero?Math.abs(hero.x-o.x)+Math.abs(hero.y-o.y):0;
          const dx=hero?o.x-hero.x:0,dy=hero?o.y-hero.y:0;
          const direction=dx===0&&dy===0?'📍':(dy<0?'↑':dy>0?'↓':'')+(dx<0?'←':dx>0?'→':'');
          const progress=Math.round(100*(o.progress||0)/OBJECTIVES.HOLD_SECONDS);
          mission.textContent=`🔷 NÚCLEO ${o.id} · ${direction} ${distance} casas · ${o.contested?'⚔️ Disputado':o.holder&&String(hero?.netId??hero?.id)===o.holder?`Capturando ${progress}%`:'Segure a posição 2s'} · ${Math.max(0,Math.ceil(o.expires-world.time))}s`;
        }else if(captured&&world.time-captured.time<4){
          mission.textContent=`🏆 ${captured.name} dominou o núcleo · +${captured.points} pts`;
        }else{
          mission.textContent=`🔷 Próximo núcleo em ${Math.max(0,Math.ceil((world.objectiveNextAt||9)-world.time))}s`;
        }
      }
    }
    if(streamMode&&streamRound){
      ui.round.textContent=streamRound.kind==='arena'?`MAPA ${streamRound.mapIndex}/${streamRound.mapTotal}`:`FASE ${streamRound.chapterNumber}/${streamRound.chapterTotal}`;
      const secs=Math.max(0,Math.ceil(streamRoundTimeLimit-(world?.time||0)));
      ui.timer.textContent=String(Math.floor(secs/60)).padStart(2,'0')+':'+String(secs%60).padStart(2,'0');
    }
    const stormNotice=$('stormNotice');
    if(stormNotice){
      stormNotice.hidden=storyMode||world.remaining>95||!['playing','spectating','online-playing','online-spectating'].includes(phase);
      if(!stormNotice.hidden)stormNotice.textContent=({blocks:'📦 BLOCOS CAINDO',meteors:'☄️ CHUVA DE METEOROS',lava:'🌋 LAVA SUBINDO'})[world.stormMode]||'⚠ ZONA FECHANDO';
    }
  }
  function persist(){try{localStorage.setItem('vyron-boom-wins',String(wins));localStorage.setItem('vyron-boom-record',String(record));}catch(_){}updateHud();}
  function addPoints(n){points+=n;if(points>record){record=points;persist();}updateHud();}
  function message(s,duration=1.8){ui.toast.textContent=s;ui.toast.classList.add('visible');ui.toast.classList.toggle('important',/⚠|☢|👁|👑|🛡|🪙/.test(s));currentToastUntil=performance.now()/1000+duration;}
  function hideOverlay(){ui.overlay.classList.add('hidden');ui.overlay.setAttribute('aria-hidden','true');}
  function showOverlay(kicker,title,desc,action,showConfig,foot){
    ui.overlay.classList.remove('outcome-victory','outcome-defeat');
    window.BoomArenaCharacterPreview?.hideVictory();
    $('defeatRecap').hidden=true;
    $('outcomeSymbol').textContent='✹';
    ui.kicker.textContent=kicker; ui.title.innerHTML=title; ui.desc.textContent=desc;
    ui.action.innerHTML='<span>▶</span> '+action;ui.config.style.display=showConfig?'flex':'none';ui.foot.textContent=foot||'';
    $('storyContinueBtn').hidden=true;ui.overlay.classList.remove('hidden');ui.overlay.removeAttribute('aria-hidden');
  }
  function showMenu(){startArrowUntil=0;arrivalHalo=null;resetDeathReport();storyMode=false;phase='menu';ui.pause.textContent='Ⅱ Pausar';$('storyCoopTouch').hidden=true;showOverlay('SUA PRÓXIMA AVENTURA COMEÇA AQUI','Pronto para <span>explodir?</span>','Destrua as caixas para descobrir poderes: super fogo, velocidade e bombas que deslizam.','COMEÇAR A JOGAR',true,'Sem cadastro. Sem instalação. Diversão instantânea.');}
  function storyStorage(){try{return localStorage;}catch(_){return {getItem:()=>null,setItem:()=>{}};}}
  function renderStoryList(){
    const data=STORY.load(storyStorage()),select=$('storyChapter'),prev=Number(select.value);
    select.textContent='';
    STORY.CHAPTERS.forEach((c,i)=>{const option=document.createElement('option');option.value=String(i);option.textContent=`${i+1}. ${c.icon} ${c.name} — ${c.bossActive?'👑 Chefão difícil':c.bots+' bot(s) · '+c.botDifficulty}${i>data.unlocked?' 🔒':''}${data.completed.includes(i)?' ✓':''}`;option.disabled=i>data.unlocked;select.append(option);});
    select.value=String(Math.min(data.unlocked,Number.isInteger(prev)&&prev>=0?prev:data.unlocked));
    const index=Number(select.value),ch=STORY.bossFor(index);
    $('storyCoopHelp').hidden=$('storyPlayers').value!=='2';
    $('storyChapterInfo').textContent=`${ch.icon} ${ch.story} · Etapa ${ch.stageInRegion}/4 · ${ch.bots} bot(s) ${ch.botDifficulty==='easy'?'iniciante(s)':ch.botDifficulty==='normal'?'normal':'difícil'}${ch.bossActive?` + 👑 ${ch.boss} (difícil, ${ch.hp} vidas)`:''} · Mapa sem fechamento · ☠ Caveiras coloridas causam penalidades temporárias.`;
    const journey=$('storyJourney');if(journey){journey.textContent='';STORY.REGIONS.forEach((region,r)=>{
      const chip=document.createElement('button');chip.type='button';chip.className='story-region-chip'+(ch.region===r?' active':'');
      chip.disabled=STORY.stageFor(r,0)>data.unlocked;chip.textContent=`${region.icon} ${region.name}`;
      chip.title=`Fases ${r*4+1} a ${r*4+4}`;
      chip.addEventListener('click',()=>{select.value=String(Math.min(data.unlocked,STORY.stageFor(r,0)));renderStoryList();});journey.append(chip);
      if(r<STORY.REGIONS.length-1){const arrow=document.createElement('span');arrow.textContent='➜';arrow.className='story-road-arrow';journey.append(arrow);}
    });}
  }
  function startStory(stage=0,{keepCarry=false}={}){
    const progress=STORY.load(storyStorage());storyStage=Math.min(progress.unlocked,STORY.clampStage(stage));storyMode=true;storyWon=false;
    storyPlayers=STORY_COOP.humanCount(Number($('storyPlayers').value));
    if(!keepCarry)storyCarry=null;
    document.body.classList.remove('story-selecting');
    round=1;points=0;soloMode='ffa';matchMode='ffa';mapName=STORY.bossFor(storyStage).map;customMap=null;setArenaDimensions('medium');
    startRound();const chapter=STORY.bossFor(storyStage);message(chapter.bossActive?`👑 Fase ${storyStage+1}: ${chapter.boss} e 3 bots!`:`${chapter.icon} Fase ${storyStage+1}: sobreviva a ${chapter.bots} bot(s)!`,3);
  }
  function streamStatus(){
    if(!streamMode||!streamDirector)return null;
    const segment=streamRound||streamDirector.current();
    return {edition:'VYRON BOOM STREAM 1.10.0',cycle:streamDirector.cycle,segment,phase,
      paused:streamPaused,seconds:Math.floor(world?.time||0),remaining:Math.max(0,Math.ceil(streamRoundTimeLimit-(world?.time||0))),
      map:mapName,mapLabel:RULES.MAP_NAMES[mapName]||mapName,chapterLabel:storyMode?STORY.bossFor(storyStage).name:null,
      focus:streamFocusId,following:isFollowing(),fixedRocksRemoved:world?.streamStoneCount||0,totalMaps:RULES.MAPS.length,
      characters:world?.characters.map(c=>({id:c.id,name:c.name,animal:c.animal,skin:c.skin,mount:c.mount,accessory:c.accessory,trail:c.trail,alive:c.alive,kills:c.kills||0,score:c.score||0,boss:!!c.boss,hp:c.hp??null,maxHp:c.maxHp??null,aiGoal:c.aiGoal,range:c.range,limit:c.limit,step:c.step,style:c.streamSkill?.name||null,hero:!!c.streamHero,shield:c.shield}))||[],
      winner:streamResult,results:streamDirector.champions(),totalMatches:streamDirector.snapshot().totalMatches,
      secondsToNext:phase==='stream-result'?Math.max(0,Math.ceil(streamShowUntil-nowSeconds())):0};
  }
  function streamViewTarget(){
    const alive=world?.characters.filter(c=>c.alive)||[];
    if(!alive.length)return;
    if(storyMode){streamFocusId=alive.some(c=>c.id===0)?0:alive.find(c=>c.boss)?.id??alive[0].id;return;}
    if(!alive.some(c=>c.id===streamFocusId)||world.time-streamFocusAt>8){
      const best=alive.slice().sort((a,b)=>(b.kills||0)-(a.kills||0)||world.bombs.filter(q=>Math.abs(q.x-b.x)+Math.abs(q.y-b.y)<4).length-world.bombs.filter(q=>Math.abs(q.x-a.x)+Math.abs(q.y-a.y)<4).length);
      const rotated=best[Math.max(0,Math.floor(world.time/8))%Math.min(best.length,3)];
      streamFocusId=rotated.id;streamFocusAt=world.time;
    }
  }
  function startStreamSegment(){
    streamRound=streamDirector.current();streamResult=null;
    storyMode=streamRound.kind==='story';storyPlayers=1;storyStage=storyMode?streamRound.chapter:0;
    storyWon=false;storyCarry=null;soloExtreme=false;soloMode='ffa';matchMode='ffa';difficulty='hard';remixEnabled=false;
    mapName=storyMode?STORY.bossFor(storyStage).map:streamRound.map;
    arenaLayout=storyMode?'classic':mapName==='chaos'?'chaos':['classic','lanes','cross','maze'][(streamRound.mapIndex+streamDirector.cycle)%4];
    setArenaDimensions(!storyMode&&mapName==='chaos'?'chaos':'medium');
    cameraMode=storyMode||mapName==='chaos'?'follow':'full';updateViewButton();
    customMap=null;round=streamRound.kind==='arena'?streamRound.mapIndex:streamRound.chapterNumber;points=0;roundKills=0;
    streamRoundTimeLimit=storyMode?(STORY.bossFor(storyStage).bossActive?190:155):(mapName==='chaos'?190:145);
    world=makeWorld();world.remaining=streamRoundTimeLimit;world.lastAlive=world.characters.length;
    FX.reset();CHARACTER_ANIM?.clear();threatCache=new Map();threatCacheAt=-100;
    visualMatchId=null;visualEventSeq=0;phase='playing';camera.initialized=false;streamFocusAt=-30;
    streamFocusId=0;shake=0;held=[];held2=[];touchDir=null;touchDir2=null;hideOverlay();
    hideDeathCard();$('defeatRecap').hidden=true;$('storyContinueBtn').hidden=true;
    $('spectatorBar').hidden=true;$('bossHud').hidden=!storyMode;$('storyExitBtn').hidden=true;
    $('storyCoopTouch').hidden=true;$('teamScoreboard').hidden=true;
    updateBossHud();updateHud();playSfx('start');
    window.dispatchEvent(new CustomEvent('vyron:stream-stage',{detail:streamStatus()}));
  }
  function startStreamExperience(){
    if(!STREAM)throw Error('stream-director.js não foi carregado');
    streamDirector=STREAM.create(RULES.MAPS,STORY.CHAPTERS.length);
    if(tiktokMode){streamPaused=false;cameraMode='full';updateViewButton();startTikTokRound();return;}
    streamPaused=false;cameraMode='follow';updateViewButton();
    startStreamSegment();
  }
  function finishStreamRound(won,champion){
    if(phase!=='playing')return;
    const segment=streamRound;
    const actualWinner=champion||world.characters.slice().sort((a,b)=>Number(b.alive)-Number(a.alive)||(b.kills||0)-(a.kills||0)||(b.score||0)-(a.score||0))[0];
    const success=segment.kind==='arena'||Boolean(won);
    const championName=segment.kind==='story'?won?world.characters[0]?.name:'CHEFÃO / BOTS':actualWinner?.name||'Sem vencedor';
    if(actualWinner){FX.emit('victory',actualWinner.x,actualWinner.y,{actor:actualWinner.id});}
    streamResult={kind:segment.kind,won:success,heroWon:Boolean(won),champion:championName,
      map:segment.kind==='arena'?RULES.MAP_NAMES[segment.map]:STORY.bossFor(segment.chapter).name,
      cycle:segment.cycle,attempt:segment.attempt,finalBoss:segment.kind==='story'&&segment.chapter===STORY.CHAPTERS.length-1&&won,
      kills:actualWinner?.kills||0,roundTime:Math.round(world.time)};
    streamDirector.finish({won:segment.kind==='story'?Boolean(won):true,winner:championName});
    phase='stream-result';streamShowUntil=nowSeconds()+(streamResult.finalBoss?12:segment.kind==='story'&&!won?4:7);
    streamFocusId=actualWinner?.id??0;
    $('bossHud').hidden=true;hideOverlay();
    playSfx(success?'win':'lose');
    window.dispatchEvent(new CustomEvent('vyron:stream-winner',{detail:streamStatus()}));
  }
  function streamMaintenance(){
    if(!streamMode||!streamDirector||streamPaused)return;
    if(phase==='stream-result'&&nowSeconds()>=streamShowUntil){if(tiktokMode)startTikTokRound();else startStreamSegment();return;}
    if(tiktokMode)return;
    if(phase==='playing')streamViewTarget();
  }
  function streamTogglePause(){
    if(!streamMode)return;
    if(!streamPaused){streamPaused=true;streamPauseStarted=nowSeconds();}
    else{if(phase==='stream-result')streamShowUntil+=nowSeconds()-streamPauseStarted;streamPaused=false;lastFrame=performance.now();}
    window.dispatchEvent(new CustomEvent('vyron:stream-pause',{detail:streamStatus()}));
  }

  // ── TikTok: regras dos jogadores do chat ─────────────────────────────────────────────
  function ttConfig(){try{return TTK()?.config?.()||{};}catch(_){return {};}}
  function ttBotCount(){const n=Number(ttConfig().bots);return Math.max(0,Math.min(12,Number.isFinite(n)?Math.round(n):6));}
  function ttKey(name){return String(name||'').normalize('NFC').trim().toLowerCase().slice(0,40);}
  function ttFind(key){return world?.characters.find(c=>c.ttKey===key)||null;}
  function ttAudioBridge(){try{const b=window.parent!==window?window.parent.__vyBoomAudio:null;return b&&b.ctx&&b.input?b:null;}catch(_){return null;}}
  function startTikTokRound(){
    const cfg=ttConfig();
    ttRoundNo++;
    if(!ttMapOrder.length)ttMapOrder=STREAM.shuffled(RULES.MAPS.filter(m=>m!=='chaos'||cfg.chaos!==false));
    mapName=ttMapOrder.shift()||'forest';
    streamRound={kind:'arena',map:mapName,mapIndex:ttRoundNo,mapTotal:0,cycle:1,attempt:1};streamResult=null;
    storyMode=false;storyPlayers=1;storyStage=0;storyWon=false;storyCarry=null;soloExtreme=false;soloMode='ffa';matchMode='ffa';difficulty='hard';remixEnabled=false;
    arenaLayout=mapName==='chaos'?'chaos':['classic','lanes','cross','maze'][ttRoundNo%4];
    const vertical=cfg.vertical!==false,mega=cfg.size==='mega',compact=cfg.size==='compact';
    setArenaDimensions(compact?(vertical?'compactv':'compact'):mega?(vertical?'megav':'mega'):(vertical?'giantv':'giant'));
    cameraMode='full';updateViewButton();
    customMap=null;round=ttRoundNo;points=0;roundKills=0;
    streamRoundTimeLimit=Math.max(60,Math.min(1800,Math.round(Number(cfg.roundSeconds)||300)));
    world=makeWorld();world.remaining=streamRoundTimeLimit;world.lastAlive=world.characters.length;
    FX.reset();CHARACTER_ANIM?.clear();threatCache=new Map();threatCacheAt=-100;ttNextCheck=0;
    visualMatchId=null;visualEventSeq=0;phase='playing';camera.initialized=false;streamFocusId=0;shake=0;
    held=[];held2=[];touchDir=null;touchDir2=null;hideOverlay();hideDeathCard();
    $('defeatRecap').hidden=true;$('storyContinueBtn').hidden=true;$('spectatorBar').hidden=true;$('bossHud').hidden=true;
    $('storyExitBtn').hidden=true;$('storyCoopTouch').hidden=true;$('teamScoreboard').hidden=true;
    updateHud();playSfx('start');
    window.dispatchEvent(new CustomEvent('vyron:tiktok-round',{detail:{round:ttRoundNo,map:mapName,label:RULES.MAP_NAMES[mapName]||mapName,seconds:streamRoundTimeLimit,cols:COLS,rows:ROWS}}));
  }
  function ttRanked(){return world.characters.slice().sort((a,b)=>(b.kills||0)-(a.kills||0)||Number(!!b.ttKey)-Number(!!a.ttKey)||Number(b.alive)-Number(a.alive)||(b.ttBest||0)-(a.ttBest||0)||(a.ttDeaths||0)-(b.ttDeaths||0));}
  function finishTikTokRound(){
    if(phase!=='playing'||!world)return;
    const ranked=ttRanked(),champ=ranked[0];
    const pack=c=>({id:c.id,name:c.name,key:c.ttKey||null,bot:!!c.ttBot,kills:c.kills||0,deaths:c.ttDeaths||0,alive:c.alive,animal:c.animal});
    streamResult={kind:'tiktok',round:ttRoundNo,map:RULES.MAP_NAMES[mapName]||mapName,champion:champ?.name||'—',championBot:!!champ?.ttBot,kills:champ?.kills||0,
      top:ranked.slice(0,5).map(pack),players:world.characters.filter(c=>c.ttKey).map(pack)};
    if(champ)FX.emit('victory',champ.x,champ.y,{actor:champ.id});
    phase='stream-result';streamShowUntil=nowSeconds()+Math.max(4,Math.min(30,Number(ttConfig().resultSeconds)||10));streamFocusId=champ?.id??0;
    playSfx('win');
    window.dispatchEvent(new CustomEvent('vyron:tiktok-result',{detail:streamResult}));
  }
  /** Lugar para (re)nascer: casa livre longe de bombas, fogo, zona fechando e de outros personagens; abre as caixas em volta. */
  function ttSpot(){
    const alive=world.characters.filter(c=>c.alive);
    const near=(x,y,r)=>world.tiles[y]?.[x]===5||world.bombs.some(b=>Math.abs(b.x-x)+Math.abs(b.y-y)<=r)||world.flames.some(f=>Math.abs(f.x-x)+Math.abs(f.y-y)<=1);
    let best=null,bestScore=-1;
    for(let i=0;i<220;i++){
      const x=1+Math.floor(Math.random()*(COLS-2)),y=1+Math.floor(Math.random()*(ROWS-2));
      const t=world.tiles[y][x];if(t!==0&&t!==2)continue;
      if(near(x,y,4))continue;
      let storm=false;for(let dy=-3;dy<=3&&!storm;dy++)for(let dx=-3;dx<=3;dx++)if(world.tiles[y+dy]?.[x+dx]===5){storm=true;break;}
      if(storm)continue;
      const d=alive.reduce((m,c)=>Math.min(m,Math.abs(c.x-x)+Math.abs(c.y-y)),99);
      if(d<4&&i<180)continue;
      // perto da ação (nem em cima de ninguém, nem perdido num canto vazio do mapa gigante)
      const center=Math.abs(x-COLS/2)/COLS+Math.abs(y-ROWS/2)/ROWS;
      const score=-Math.abs(Math.min(d,30)-8)-center*4+Math.random()*2;
      if(score>bestScore){bestScore=score;best=[x,y];}
    }
    if(!best)best=STARTS[Math.floor(Math.random()*STARTS.length)]||[1,1];
    const [x,y]=best;
    // casa livre + uma cruz aberta (sempre dá para fugir da primeira bomba)
    for(const [dx,dy] of [[0,0],[1,0],[-1,0],[0,1],[0,-1],[2,0],[-2,0],[0,2],[0,-2]]){
      const cx=x+dx,cy=y+dy;if(cx<=0||cy<=0||cx>=COLS-1||cy>=ROWS-1)continue;
      if(world.tiles[cy][cx]===2){world.tiles[cy][cx]=0;world.hiddenItems.delete(key(cx,cy));}
    }
    world.items.delete(key(x,y));
    return best;
  }
  function ttPlace(c,x,y){
    Object.assign(c,{x,y,visualX:x,visualY:y,moveFromX:x,moveFromY:y,moveStart:-100,prev:null,aiPlan:null,aiStuck:0,aiOpponentState:null,aiThreatDelay:null,
      aiWait:.6,aiNextBombTime:world.time+1.6,aiRetreatUntil:0,streamMoveAvailableAt:world.time+.4,lastMove:world.time});
  }
  function ttNewChar(name,{key:k=null,bot=false}={}){
    const id=world.characters.reduce((m,c)=>Math.max(m,c.id),-1)+1;
    const [x,y]=ttSpot();
    const look=STREAM.costumes(1,Math.random,id)[0];
    const c={id,team:null,name:String(name).slice(0,24),color:COLORS[id%COLORS.length],animal:look.animal,skin:look.skin,accessory:look.accessory,mascotParts:MASCOTS.normalize(),trail:look.trail,mount:look.mount,
      x,y,visualX:x,visualY:y,alive:true,shield:0,moves:0,range:2,limit:1,bombStyles:['classic'],bombStyle:'classic',kick:false,dash:false,remote:false,dashLast:-100,portalLast:-100,step:.235,lastMove:-1,
      invulnerableUntil:world.time+3.5,tiePriority:Math.random(),eliminatedAt:null,kills:0,score:0,aiWait:.6,prev:null,drawJitter:Math.random()*10,facing:'down',walkUntil:0,moveFromX:x,moveFromY:y,moveStart:-100,moveDuration:.15,
      aiGoal:'explorar',aiPlan:null,aiStuck:0,aiOpponentState:null,aiStance:'balanced',aiThreatDelay:null,aiNextBombTime:world.time+1.6,aiTier:'hard',aiRole:OBJECTIVES.roleFor(id),
      streamDriven:true,streamMoveAvailableAt:world.time+.4,ttKey:k,ttBot:bot,ttJoinedAt:world.time,ttLives:1,ttDeaths:0,ttBest:0};
    STREAM_BALANCE?.applyProfiles([c],{story:false,random:Math.random});
    c.limit=1;c.shield=0;
    world.characters.push(c);world.lastAlive=world.characters.filter(z=>z.alive).length;
    return c;
  }
  function ttRevive(c){
    const [x,y]=ttSpot();
    ttPlace(c,x,y);
    Object.assign(c,{alive:true,eliminatedAt:null,invulnerableUntil:world.time+3.5,shield:0,range:Math.min(c.range,2),limit:1,kick:false,dash:false,remote:false,bombStyles:['classic'],bombStyle:'classic',ttOrder:null,ttDeadSeen:false,ttLives:(c.ttLives||1)+1,ttLifeStart:world.time});
    for(const k of ['slowUntil','weakUntil','confuseUntil','shortFlameUntil','bombDelayUntil','shockUntil'])if(c[k])c[k]=0;
    world.lastAlive=world.characters.filter(z=>z.alive).length;
  }
  /** "jogar" no chat: entra (personagem novo), volta (se morreu) ou fica onde está. */
  function ttJoin(name,opts={}){
    if(!tiktokMode||!world)return {status:'wait'};
    const k=ttKey(opts.key||name);if(!k)return {status:'invalid'};
    if(phase!=='playing')return {status:'wait'};
    let c=ttFind(k);
    if(c&&c.alive)return {status:'alive',id:c.id,x:c.x,y:c.y};
    const cfg=ttConfig();
    if(c){
      if(world.time<(c.ttRespawnAt||0)&&!opts.force)return {status:'cooldown',id:c.id,wait:Math.ceil(c.ttRespawnAt-world.time)};
      if(name)c.name=String(name).slice(0,24);
      ttRevive(c);return {status:'revived',id:c.id,x:c.x,y:c.y};
    }
    const max=Math.max(2,Math.min(80,Number(cfg.maxPlayers)||40));
    if(world.characters.filter(z=>z.ttKey&&z.alive).length>=max)return {status:'full',max};
    c=ttNewChar(name,{key:k});
    return {status:'joined',id:c.id,x:c.x,y:c.y};
  }
  /** Ordem do chat para o próprio personagem. */
  function ttOrder(name,kind,arg){
    const c=ttFind(ttKey(name));if(!c||!c.alive||phase!=='playing')return false;
    const until=world.time+(kind==='hunt'?14:kind==='bomb'?2:6);
    if(kind==='bomb'){c.ttOrder={kind,until};return true;}
    if(kind==='hunt'){
      let target=null;
      if(arg){const t=ttKey(arg).replace(/^@/,'');target=world.characters.find(z=>z.alive&&z!==c&&(z.ttKey===t||ttKey(z.name).includes(t)));}
      c.ttOrder={kind,until,target:target?.id??null,label:target?.name||null};return target?target.name:true;
    }
    const dir={up:[0,-1],down:[0,1],left:[-1,0],right:[1,0]}[kind];if(!dir)return false;
    const x=Math.max(1,Math.min(COLS-2,c.x+dir[0]*9)),y=Math.max(1,Math.min(ROWS-2,c.y+dir[1]*9));
    c.ttOrder={kind:'go',until,x,y};return true;
  }
  /** Bônus (presente, seguir): vale para o personagem da pessoa; quem não está jogando entra. */
  function ttPerk(name,kind){
    let c=ttFind(ttKey(name));
    if(!c||!c.alive){const r=ttJoin(name,{force:true});if(!['joined','revived','alive'].includes(r.status))return null;c=ttFind(ttKey(name));}
    if(!c)return null;
    if(kind==='shield'){c.shield=Math.min(3,(c.shield||0)+1);FX.emit('shield',c.x,c.y,{actor:c.id});playSfx('shield');}
    else if(kind==='fire')c.range=Math.min(8,(c.range||2)+1);
    else if(kind==='bomb')c.limit=Math.min(5,(c.limit||1)+1);
    else if(kind==='speed')c.step=Math.max(.15,(c.step||.235)*.9);
    else if(kind==='star'){c.shield=Math.min(3,(c.shield||0)+1);c.range=Math.min(8,(c.range||2)+1);c.limit=Math.min(5,(c.limit||1)+1);FX.emit('shield',c.x,c.y,{actor:c.id});playSfx('power');}
    return {id:c.id,x:c.x,y:c.y};
  }
  /** Um passo (caminho mais curto por casas livres e seguras) em direção a (tx,ty). */
  function ttStep(c,tx,ty){
    const free=(x,y)=>safeStep(x,y)&&!world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y)&&!STORY.CURSES[world.items.get(key(x,y))];
    const start=key(c.x,c.y),prev=new Map([[start,null]]),queue=[[c.x,c.y]];
    let found=null,bestNode=null,bestDist=Math.abs(c.x-tx)+Math.abs(c.y-ty);
    for(let i=0;i<queue.length&&i<3000;i++){
      const [x,y]=queue[i];
      const d=Math.abs(x-tx)+Math.abs(y-ty);if(d<bestDist){bestDist=d;bestNode=[x,y];}
      if(x===tx&&y===ty){found=[x,y];break;}
      for(const [dx,dy] of [[1,0],[-1,0],[0,1],[0,-1]]){
        const nx=x+dx,ny=y+dy,id=key(nx,ny);
        if(prev.has(id)||!inBounds(nx,ny)||!free(nx,ny)||dangerAt(nx,ny,1.6)>=2)continue;
        prev.set(id,key(x,y));queue.push([nx,ny]);
      }
    }
    const goal=found||bestNode;if(!goal)return null;
    let cur=key(goal[0],goal[1]),back=prev.get(cur);
    while(back&&back!==start){cur=back;back=prev.get(cur);}
    if(!back)return null;
    const [nx,ny]=cur.split(',').map(Number);return [nx-c.x,ny-c.y];
  }
  /** Mortes (tempo para voltar), recordes de sobrevivência e os bots que completam a arena. */
  function ttMaintain(){
    const cfg=ttConfig();
    for(const c of world.characters){
      if(c.alive){if(c.ttKey)c.ttBest=Math.max(c.ttBest||0,world.time-(c.ttLifeStart??c.ttJoinedAt??0));continue;}
      if(c.ttDeadSeen)continue;
      c.ttDeadSeen=true;c.ttDeaths=(c.ttDeaths||0)+1;
      c.ttRespawnAt=world.time+(c.ttBot?6:Math.max(0,Math.min(60,Number.isFinite(+cfg.respawnSeconds)&&cfg.respawnSeconds!==""&&cfg.respawnSeconds!=null?+cfg.respawnSeconds:4)));
      const killer=c.ttKiller!=null?world.characters.find(z=>z.id===c.ttKiller):null;
      window.dispatchEvent(new CustomEvent('vyron:tiktok-death',{detail:{id:c.id,name:c.name,key:c.ttKey||null,bot:!!c.ttBot,killer:killer&&killer!==c?{id:killer.id,name:killer.name,key:killer.ttKey||null,kills:killer.kills||0}:null,self:killer===c,x:c.x,y:c.y}}));
      c.ttKiller=null;
    }
    if(world.time<ttNextCheck)return;
    ttNextCheck=world.time+.5;
    // automático: quem tem "volta sozinho" (seguidor, presente) ou a opção ligada para todos
    for(const c of world.characters)if(!c.alive&&c.ttKey&&world.time>=(c.ttRespawnAt||0)&&(cfg.autoRespawn||world.time<(c.ttAutoUntil||0))&&world.remaining>20){ttRevive(c);window.dispatchEvent(new CustomEvent('vyron:tiktok-back',{detail:{id:c.id,name:c.name,key:c.ttKey}}));}
    // caçada automática: de vez em quando cada um sai atrás do rival mais perto (no mapa gigante ninguém fica sozinho)
    if(cfg.autoHunt!==false)for(const c of world.characters){
      if(!c.alive||c.ttOrder||Math.random()>.05)continue;
      let near=99;for(const z of world.characters)if(z!==c&&z.alive)near=Math.min(near,Math.abs(z.x-c.x)+Math.abs(z.y-c.y));
      if(near>5&&near<99)c.ttOrder={kind:"hunt",until:world.time+12,target:null,auto:true};
    }
    // bots: somem aos poucos quando o chat entra (2 jogadores do chat = 1 bot a menos)
    const humans=world.characters.filter(c=>c.ttKey&&c.alive).length;
    const want=Math.max(cfg.keepOneBot===false?0:Math.min(1,ttBotCount()),ttBotCount()-Math.floor(humans/2));
    let bots=world.characters.filter(c=>c.ttBot&&c.alive).length;
    if(bots<want&&world.remaining>25){
      const dead=world.characters.filter(c=>c.ttBot&&!c.alive&&world.time>=(c.ttRespawnAt||0));
      for(const c of dead){if(bots>=want)break;ttRevive(c);bots++;}
    }
  }
  function ttStatus(){
    if(!tiktokMode)return null;
    return {round:ttRoundNo,map:mapName,mapLabel:RULES.MAP_NAMES[mapName]||mapName,phase,paused:streamPaused,cols:COLS,rows:ROWS,W,H,T,
      seconds:Math.floor(world?.time||0),remaining:Math.max(0,Math.ceil(streamRoundTimeLimit-(world?.time||0))),limit:streamRoundTimeLimit,
      secondsToNext:phase==='stream-result'?Math.max(0,Math.ceil(streamShowUntil-nowSeconds())):0,storm:!!world&&world.remaining<95,
      characters:(world?.characters||[]).map(c=>({id:c.id,name:c.name,key:c.ttKey||null,bot:!!c.ttBot,alive:c.alive,kills:c.kills||0,deaths:c.ttDeaths||0,
        x:c.visualX??c.x,y:c.visualY??c.y,shield:c.shield||0,range:c.range,limit:c.limit,animal:c.animal,respawnIn:c.alive?0:Math.max(0,Math.ceil((c.ttRespawnAt||0)-(world?.time||0))),
        order:c.ttOrder?.kind||null,best:Math.round(c.ttBest||0)})),
      result:streamResult};
  }

  function startMatch(){storyMode=false;ensureChaosPreset(false);round=1;points=0;startRound();}
  function startRound(){
    ensureChaosPreset(false);
    if(!onlineMode&&!storyMode&&remixEnabled&&!customMap&&mapName!=='chaos'){
      mapName=REMIX?.next(mapName,RULES.MAPS,Math.random)||mapName;
      $('mapChoices').querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b.dataset.map===mapName));
    }
    $('spectatorBar').hidden=true;document.body.classList.remove('is-spectating');spectatorTargetId=null;ui.pause.disabled=false;roundKills=0;shieldMatchSaved=false;CHARACTER_ANIM?.clear();world=makeWorld();FX.reset();threatCache=new Map();threatCacheAt=-100;visualMatchId=null;visualEventSeq=0;phase='playing';camera.initialized=false;shake=0;held=[];held2=[];touchDir=null;touchDir2=null;ui.pause.textContent='Ⅱ Pausar';queuedTurn=null;lastMoveDirection=null;hideOverlay();beginLocalIntro();updateHud();
    $('bossHud').hidden=!storyMode;$('storyExitBtn').hidden=!storyMode;
    $('storyCoopTouch').hidden=!(storyMode&&storyPlayers===2);
    document.querySelector('.keyboard-hint').textContent=storyMode&&storyPlayers===2?'⌨ P1: WASD + ESPAÇO · P2: SETAS + ENTER · P2 poderes: I impulso, O detonar, U tipo · Mesmo dispositivo.':'⌨ WASD ou SETAS para mover · ESPAÇO bomba · B tipo · SHIFT impulso · R detonar';
    updateBossHud();
    const aid=SHIELD.plan(shieldCareer);
    const badge=$('shieldHelpStatus');if(badge)badge.textContent=`🛡 ${aid.label.toUpperCase()} · ${world.characters[0].shield} INICIAL`;
    message(`🛡 ${aid.label}: ${world.characters[0].shield} escudo(s) · Proteção inicial: 4 segundos`,2.7);
    playSfx('start');
  }
  function pause(){if(phase!=='playing')return;phase='paused';held=[];touchDir=null;ui.pause.textContent='▶ Continuar';showOverlay('INTERVALO NA ARENA','Jogo <span>pausado</span>','Sua partida está parada. Volte quando estiver pronto.','CONTINUAR A PARTIDA',false,'Dica: use os obstáculos como proteção.');}
  function resume(){if(phase!=='paused')return;phase='playing';ui.pause.textContent='Ⅱ Pausar';hideOverlay();lastFrame=performance.now();}
  function updateBossHud(){
    const b=storyMode?world?.characters.find(c=>c.boss):null;
    $('bossHud').hidden=!b||!['playing','spectating','paused','online-playing','online-spectating'].includes(phase);
    if(!b)return;
    $('bossHudName').textContent=`👑 ${b.name}`;
    $('bossHudLife').textContent=`${Math.max(0,b.hp||0)}/${b.maxHp}`;
    $('bossHudFill').style.width=`${Math.max(0,100*(b.hp||0)/b.maxHp)}%`;
  }
  function finishRound(won,champion=null){
    if(!['playing','spectating'].includes(phase))return;
    if(streamMode){if(tiktokMode)finishTikTokRound();else finishStreamRound(won,champion);return;}
    if(!shieldMatchSaved){
      const me=world?.characters?.[0];
      shieldCareer=SHIELD.record(shieldCareer,{won,moves:me?.moves||0,activeSeconds:Math.max(0,Math.min(world?.time||0,me?.eliminatedAt??world?.time??0))});
      SHIELD.save(shieldStorage,shieldCareer);shieldMatchSaved=true;
    }
    if(storyMode){
      storyWon=Boolean(won);phase='result';held=[];held2=[];touchDir=null;touchDir2=null;$('spectatorBar').hidden=true;
      document.body.classList.remove('is-spectating');$('bossHud').hidden=true;
      const chapter=STORY.bossFor(storyStage);
      if(won){STORY.win(storyStorage(),storyStage);wins++;addPoints(300);persist();playSfx('win');}
      else playSfx('lose');
      const earnedCoins=APPEARANCE.earnSolo({won,kills:roundKills});
      const final=storyStage===STORY.CHAPTERS.length-1;
      const title=won?final?'Você concluiu a <span>jornada!</span>':chapter.bossActive?'Chefão <span>derrotado!</span>':'Trilha <span>conquistada!</span>':chapter.bossActive?'O chefão <span>venceu!</span>':'Os bots <span>venceram!</span>';
      const desc=(won?`${chapter.bossActive?chapter.boss+' foi derrotado!':'Você venceu os adversários!'} ${final?'Campanha concluída!':'A próxima fase foi desbloqueada.'}`:`Tente novamente: ${chapter.bots} bot(s)${chapter.bossActive?' e um chefão difícil':''} aguardam você.`)+` 🪙 +${earnedCoins} moedas.`;
      showOverlay(`📖 HISTÓRIA · CAPÍTULO ${storyStage+1}`,title,desc,won?(final?'RECOMEÇAR A HISTÓRIA':'PRÓXIMO CAPÍTULO'):'TENTAR NOVAMENTE',false,'O progresso dos capítulos fica salvo neste navegador.');
      ui.overlay.classList.add(won?'outcome-victory':'outcome-defeat');$('outcomeSymbol').textContent=won?'🏆':'👑';
      if(!won)showResultDeathReport();
      if(!won){
        // Continue pago salva só itens positivos dos heróis, sem pular a fase.
        storyCarry=world.characters.slice(0,storyPlayers).map(c=>STORY_COOP.carryPower(c));
        const price=STORY_COOP.continueCost(storyStage),coins=APPEARANCE.localCoins();
        const btn=$('storyContinueBtn');btn.hidden=false;btn.disabled=coins<price;
        btn.textContent=coins>=price?`🪙 CONTINUAR NA FASE ${storyStage+1} · ${price} MOEDAS`:`🪙 CONTINUAR: ${price} MOEDAS · FALTAM ${price-coins}`;
        ui.foot.textContent=`Moedas da campanha neste navegador: ${coins}. Continue mantém poderes; tentar novamente reinicia sem bônus.`;
      }else storyCarry=null;
      if(won)window.BoomArenaCharacterPreview?.showVictory(APPEARANCE.getSelection());
      return;
    }
    phase='result';held=[];touchDir=null;$('spectatorBar').hidden=true;document.body.classList.remove('is-spectating');spectatorTargetId=null;
    if(won){const p=world.characters[0];FX.emit('victory',p.x,p.y,{actor:p.id});wins++;addPoints(300);persist();playSfx('win');}
    else playSfx('lose');
    const earnedCoins=APPEARANCE.earnSolo({won,kills:roundKills});
    const final=round===3;
    const title=won?(matchMode==='ffa'?'Você <span>venceu!</span>':'Seu time <span>venceu!</span>'):'Fim de <span>rodada!</span>';
    const desc=(won?(matchMode==='ffa'?'Você conquistou a rodada!':'Seu time conquistou a rodada!'):(champion?`Vencedor: ${champion.name}. `:'Os rivais venceram esta rodada. '))+' Pontuação da partida: '+fnum(points)+`. 🪙 +${earnedCoins} moedas.`+(final?' Torneio encerrado!':' Prepare-se para a próxima arena.');
    showOverlay(final?'TORNEIO CONCLUÍDO':('RODADA '+round+' FINALIZADA'),title,desc,final?'JOGAR NOVAMENTE':'PRÓXIMA RODADA',false,won?'★ Vitória registrada!':'Cada partida é uma chance de melhorar.');
    ui.overlay.classList.add(won?'outcome-victory':'outcome-defeat');
    $('outcomeSymbol').textContent=won?'🏆':'✦';
    if(!won)showResultDeathReport();
    if(won)window.BoomArenaCharacterPreview?.showVictory(APPEARANCE.getSelection());
    updateHud();
  }
  function continueStoryWithCoins(){
    if(!storyMode||phase!=='result'||storyWon)return false;
    const cost=STORY_COOP.continueCost(storyStage);
    if(!APPEARANCE.spendStoryCoins(cost)){message('🪙 Moedas insuficientes. Você pode tentar novamente sem bônus.',3);return false;}
    const stage=storyStage;startStory(stage,{keepCarry:true});
    message(`🪙 Você continuou na fase ${stage+1} com seus poderes!`,2.5);return true;
  }
  function runAction(){initAudio();if(phase==='menu'){startMatch();}else if(phase==='paused'){resume();}else if(phase==='result'){
    if(storyMode){startStory(storyWon?(storyStage+1)%STORY.CHAPTERS.length:storyStage);return;}
    if(round>=3)startMatch();else {round++;startRound();}
  }}
  function canSlideBomb(b,x,y){
    return floorTile(x,y)&&!world.bombs.some(o=>o!==b&&o.x===x&&o.y===y)
      &&!world.characters.some(c=>c.alive&&c.x===x&&c.y===y);
  }
  function kickBomb(c,b,dx,dy){
    if(!c.kick||!canSlideBomb(b,b.x+dx,b.y+dy))return false;
    const step=ABILITIES.slideBombStep(b,world.portals,dx,dy,(x,y)=>canSlideBomb(b,x,y));
    if(!step.moved)return false;
    b.dx=step.blockedPortal?0:dx;b.dy=step.blockedPortal?0:dy;b.nextSlide=world.time+.14;
    if(step.teleported){b.visualX=b.x;b.visualY=b.y;FX.emit('portal',step.source.x,step.source.y);FX.emit('portal',b.x,b.y);}
    if(c.id===0){message('🛼 Bomba deslizando!',1);playSfx('drop');}
    return true;
  }
  function moveChar(c,dx,dy){
    if(!c.alive)return false;
    // O detector de explosões não pode transformar a fuga em passos por quadro.
    // O mesmo relógio limita caminhadas, fugas e movimentos após plantar bombas.
    if(streamMode&&c.streamDriven&&!STREAM_BALANCE?.canMove(c,world.time,STORY.slowdown(c,world.time)))return false;
    if(STORY.confused?.(c,world.time)){dx=-dx;dy=-dy;}
    const nx=c.x+dx,ny=c.y+dy;
    if(!floorTile(nx,ny))return false;
    const blocking=tileBomb(nx,ny);
    if(blocking&&!kickBomb(c,blocking,dx,dy))return false;
    c.moveFromX=c.visualX;c.moveFromY=c.visualY;c.moveStart=world.time;c.moveDuration=Math.max(.09,c.step*.92);
    c.prev=[c.x,c.y];c.x=nx;c.y=ny;
    if(c.id===0)c.moves=(c.moves||0)+1;
    const gimmick=GIMMICKS.apply(world,c,dx,dy,(gx,gy)=>floorTile(gx,gy)&&!tileBomb(gx,gy)&&!world.characters.some(other=>other!==c&&other.alive&&other.x===gx&&other.y===gy));
    if(gimmick&&c.id===0){message(({spring:'🍄 Salto especial!',wind:'🌬 Rajada!',ice:'❄ Gelo escorregadio!',boost:'⚡ Piso turbo!'})[gimmick.kind],.95);}
    c.facing=dx>0?'right':dx<0?'left':dy<0?'up':'down';
    c.walkUntil=performance.now()/1000+Math.max(.15,(c.step||.185)*1.1);
    if(world.items.has(key(nx,ny))){collect(c,world.items.get(key(nx,ny)));world.items.delete(key(nx,ny));}
    // Collect any power on the landing cell after an ice/wind/spring displacement.
    if((c.x!==nx||c.y!==ny)&&world.items.has(key(c.x,c.y))){collect(c,world.items.get(key(c.x,c.y)));world.items.delete(key(c.x,c.y));}
    usePortal(c);
    if(streamMode&&c.streamDriven)STREAM_BALANCE?.recordMove(c,world.time,STORY.slowdown(c,world.time));
    return true;
  }
  function usePortal(c){
    if(world.time-(c.portalLast??-100)<ABILITIES.PORTAL_COOLDOWN)return false;
    const destination=ABILITIES.portalDestination(world.portals,c.x,c.y);
    if(!destination||!floorTile(destination.x,destination.y)||isStorm(destination.x,destination.y)||tileBomb(destination.x,destination.y)||
       world.characters.some(o=>o!==c&&o.alive&&o.x===destination.x&&o.y===destination.y))return false;
    const origin={x:c.x,y:c.y};
    c.x=destination.x;c.y=destination.y;c.portalLast=world.time;
    c.visualX=c.x;c.visualY=c.y;c.moveFromX=c.x;c.moveFromY=c.y;c.moveStart=-100;
    FX.emit('portal',origin.x,origin.y,{actor:c.id});FX.emit('portal',c.x,c.y,{actor:c.id});
    if(world.items.has(key(c.x,c.y))){collect(c,world.items.get(key(c.x,c.y)));world.items.delete(key(c.x,c.y));}
    if(c.id===0){camera.initialized=false;markArrival(c.x,c.y);message('🌀 Portal mágico!');playSfx('portal');}
    return true;
  }
  function advanceSlidingBombs(){
    for(const b of world.bombs){
      if(!b.dx&&!b.dy)continue;
      if(world.time<(b.nextSlide||0))continue;
      const step=ABILITIES.slideBombStep(b,world.portals,b.dx,b.dy,(x,y)=>canSlideBomb(b,x,y));
      if(step.moved){
        b.nextSlide=world.time+.14;
        if(step.teleported){b.visualX=b.x;b.visualY=b.y;FX.emit('portal',step.source.x,step.source.y);FX.emit('portal',b.x,b.y);}
        if(step.blockedPortal){b.dx=0;b.dy=0;}
      }else{b.dx=0;b.dy=0;}
    }
  }
  function collect(c,type){
    if(type==='fire')c.range=Math.min(c.range+2,c.streamHero?12:9);
    if(type==='bomb')c.limit=Math.min(c.limit+1,5);
    if(type==='speed'){c.step=Math.max(storyMode&&c.id>=storyPlayers?STORY_COOP.botSpeedFloor(c.aiTier):.09,c.step*.83);c.speedBoost=(c.speedBoost||0)+1;}
    if(STORY.CURSES[type])STORY.applySkull(c,world.time,type);
    const shieldGranted=type==='shield'?SHIELD.collect(c):false;
    if(type==='slide')c.kick=true;
    if(type==='dash')c.dash=true;
    if(type==='remote')c.remote=true;
    if(type==='freeze'){const hits=BOMBS.freezeNear(world.bombs,c.x,c.y,world.time);spawnParticles((c.x+.5)*T,(c.y+.5)*T,'#b3f4ff',16,.6);if(hits&&c.id===0)message('❄️ '+hits+' bomba(s) congelada(s) por 2 segundos!');}
    if(BOMBS.isBonus(type))BOMBS.unlock(c,type);
    FX.emit('pickup',c.x,c.y,{actor:c.id,power:type});
    if(c.id===0||storyMode&&storyPlayers===2&&c.id===1){
      if(!STORY.CURSES[type])addPoints(25);
      message(type==='shield'&&!shieldGranted?'🛡 Escudo convertido em pontos: limite de proteção atingido.':{fire:'🔥 Fogo ampliado: +2 casas!',bomb:'💣 Mais uma bomba!',speed:'⚡ Velocidade aumentada!',shield:'🛡 Escudo equipado!',slide:'🛼 Empurre bombas para fazê-las deslizar!',dash:'💨 Impulso liberado! SHIFT para usar.',remote:'⚡ Detonador liberado! Aperte R.',spark:'✨ Bomba Mau Contato! Pavio imprevisível de 0,65 a 5 segundos.',flare:'☀️ Bomba Solar! +2 casas de alcance e 3 segundos.',titan:'💜 Bomba Titã! +3 casas de alcance e 3 segundos.',freeze:'❄️ Gelo! Congela por 2 segundos as bombas a até 3 casas.',skull:'☠️ Caveira roxa: lentidão por 7 segundos.',skullgreen:'☣️ Caveira verde: trava você em apenas 1 bomba por 8 segundos.',skullred:'🜏 Caveira vermelha: caminhada confusa por 6,5 segundos.',skullorange:'🟠 Caveira laranja: alcance das bombas reduzido por 7 segundos.',skullblue:'🔵 Caveira azul: intervalo entre bombas por 8 segundos.'}[type]);
      playSfx(STORY.CURSES[type]?'warning':'power');
    }
  }
  function placeBomb(c){
    if(!['playing','spectating'].includes(phase)||!c.alive)return false;
    if(world.bombs.filter(b=>b.owner===c.id).length>=STORY.bombLimit(c,world.time)||tileBomb(c.x,c.y)||!STORY.bombReady(c,world.time))return false;
    world.bombs.push({...BOMBS.create({...c,range:STORY.bombRange(c,world.time)},c.id,nextBombId++,c.x,c.y),visualX:c.x,visualY:c.y});
    STORY.bombPlanted(c,world.time);
    FX.emit('plant',c.x,c.y,{actor:c.id});
    if(c.id===0||storyMode&&storyPlayers===2&&c.id===1)playSfx('drop');
    return true;
  }
  function useDash(c){
    if(!c.alive||!(ABILITIES.canDash(c,world.time)||MOUNT_ART?.canSprint(c,world.time,storyMode&&!onlineMode)))return false;
    const isMountSprint=!ABILITIES.canDash(c,world.time)&&MOUNT_ART?.canSprint(c,world.time,storyMode&&!onlineMode);
    const preferred=storyMode&&storyPlayers===2&&c.id===1?touchDir2||held2[held2.length-1]:touchDir||held[held.length-1];
    const direction=DIR_VEC[preferred||c.facing]||[0,1];
    const path=ABILITIES.dashPath(world.tiles,world.bombs,c.x,c.y,...direction);
    if(!path.length)return false;
    const origin={x:c.x,y:c.y};if(isMountSprint)c.mountSprintLast=world.time;else c.dashLast=world.time;c.lastMove=world.time;
    c.facing=direction[0]>0?'right':direction[0]<0?'left':direction[1]<0?'up':'down';
    for(const target of path){
      c.x=target.x;c.y=target.y;
      if(world.items.has(key(c.x,c.y))){collect(c,world.items.get(key(c.x,c.y)));world.items.delete(key(c.x,c.y));}
      if(ABILITIES.portalAt(world.portals,c.x,c.y))break;
    }
    c.moveFromX=origin.x;c.moveFromY=origin.y;c.visualX=origin.x;c.visualY=origin.y;
    c.moveStart=world.time;c.moveDuration=.18;c.walkUntil=performance.now()/1000+.23;
    FX.emit('dash',origin.x,origin.y,{actor:c.id});FX.emit('dash',c.x,c.y,{actor:c.id});
    if(isMountSprint)spawnParticles((c.x+.5)*T,(c.y+.5)*T,MOUNT_ART.auraColor(c.mount),10,.5);
    usePortal(c);
    if(c.id===0||storyMode&&storyPlayers===2&&c.id===1)playSfx('dash');
    return true;
  }
  function useRemote(c){
    if(!c.alive||!c.remote)return false;
    const bomb=ABILITIES.oldestRemoteBomb(world.bombs,c.id);
    if(!bomb)return false;
    bomb.age=bomb.fuse;FX.emit('remote',bomb.x,bomb.y,{actor:c.id});
    if(c.id===0||storyMode&&storyPlayers===2&&c.id===1){message('⚡ Bomba detonada!');playSfx('remote');}
    return true;
  }
  function handleAbility(action,playerId=0){
    if(phase==='online-playing'&&playerId===0){initAudio();window.BoomArenaNetwork?.useAbility(action);return;}
    if(phase!=='playing'||playerId===1&&(!storyMode||storyPlayers!==2))return;
    const me=world.characters[playerId];
    if(action==='dash')useDash(me);
    if(action==='remote')useRemote(me);
  }
  function trace(b,visit,terrain=world.tiles){
    BLAST.trace(terrain,b,visit);
  }
  function threatenedByBomb(x,y,b){
    if(x===b.x&&y===b.y)return true;
    if(x!==b.x&&y!==b.y)return false;
    const dist=Math.abs(x-b.x)+Math.abs(y-b.y);if(dist>b.range)return false;
    const dx=Math.sign(x-b.x),dy=Math.sign(y-b.y);
    for(let i=1;i<dist;i++){const cx=b.x+dx*i,cy=b.y+dy*i;if(world.tiles[cy][cx]!==0)return false;}
    return true;
  }
  let chainAt=-1,chainCount=-1,chainCache=[];
  function chainTimes(){
    if(chainAt!==world.time||chainCount!==world.bombs.length){
      chainCache=BLAST.chainTimes(world.tiles,world.bombs,world.time,world.flames);
      chainAt=world.time;chainCount=world.bombs.length;
    }
    return chainCache;
  }
  function dangerAt(x,y,horizon=1.3){
    if(isStorm(x,y))return 50;
    if((world.chaosHazards||[]).some(h=>h.x===x&&h.y===y&&h.end>world.time&&h.impact-world.time<=horizon))return 22;
    // Notice meteor and lava impacts at actual scheduled landing times.
    if(!storyMode&&(world.stormDrops||[]).some(d=>!d.done&&d.x===x&&d.y===y&&d.land-world.time<=horizon))return 16;
    for(const f of world.flames)if(f.x===x&&f.y===y)return 50;
    let danger=0;const seconds=chainTimes();
    for(let i=0;i<world.bombs.length;i++){
      const b=world.bombs[i];
      if(threatenedByBomb(x,y,b)){
        const until=seconds[i];
        if(until<=horizon)danger=Math.max(danger,16);
        else danger=Math.max(danger,2);
      }
    }
    // Anticipate the approaching storm.
    if(!storyMode&&world.remaining<95&&world.remaining>0){
      const nextRing=Math.min(7,Math.floor((95-world.remaining)/12)+2);
      const secsUntil=12-((95-world.remaining)%12);
      if(secsUntil<2.8&&isStorm(x,y,nextRing))danger=Math.max(danger,10);
    }
    return danger;
  }
  function safeStep(x,y){return floorTile(x,y)&&!tileBomb(x,y)&&!world.flames.some(f=>f.x===x&&f.y===y)&&!isStorm(x,y);}
  function chooseStreamEscape(c,optimal){
    if(!streamMode||c.streamHero||!optimal||!STREAM?.escapeDirection)return optimal;
    // A fuga enfraquecida nunca atravessa uma parede, bomba, chama ativa ou
    // outro competidor; apenas escolhe pior entre os desvios permitidos.
    const legal=DIRS.filter(([dx,dy])=>{
      const x=c.x+dx,y=c.y+dy;
      return safeStep(x,y)&&!world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y);
    });
    return STREAM.escapeDirection(optimal,legal,Math.random);
  }
  function escapeRoute(c){
    const visited=new Set([key(c.x,c.y)]),queue=[{x:c.x,y:c.y,first:null,depth:0}];
    let visits=0;
    while(queue.length&&visits++<90){
      const p=queue.shift();
      if(p.depth>0&&dangerAt(p.x,p.y,2.3)<1)return chooseStreamEscape(c,p.first);
      if(p.depth>=7)continue;
      for(const [dx,dy] of DIRS){
        const x=p.x+dx,y=p.y+dy,k=key(x,y);
        if(visited.has(k)||!safeStep(x,y)||dangerAt(x,y,Math.min(2.2,(p.depth+1)*c.step+.38))>=16)continue;
        visited.add(k);queue.push({x,y,first:p.first||[dx,dy],depth:p.depth+1});
      }
    }
    return null;
  }
  // A retirada precisa ser possível DENTRO do pavio real, não apenas existir no mapa.
  // A previsão inclui a corrente de outras bombas que pode antecipar a detonação.
  function predictedBombRange(c){
    const bonus=BOMBS.TYPES[BOMBS.normalize(c.bombStyle)]?.rangeBonus||0;
    return Math.min(12,STORY.bombRange(c,world.time)+bonus);
  }
  function predictedBombFuse(c){return BOMBS.normalize(c.bombStyle)==='spark'?BOMBS.MISFIRE_MIN:BOMBS.FUSE_SECONDS;}
  function escapeOwnBombPlan(c,x=c.x,y=c.y){
    const step=c.step*STORY.slowdown(c,world.time)*(storyMode&&c.aiTier==='easy'||difficulty==='easy'?1.55:1.25);
    return BOT_DUEL.escapePlan({tiles:world.tiles,actor:{x,y},range:predictedBombRange(c),
      fuse:predictedBombFuse(c),step,delay:.22,bombs:world.bombs,
      characters:world.characters.filter(z=>z!==c&&z.alive),flames:world.flames,now:world.time,
      danger:(nx,ny,eta)=>dangerAt(nx,ny,eta+.35)});
  }
  function canEscapeOwnBomb(c){return !!escapeOwnBombPlan(c);}
  function botDecision(c,dt){
    const aiDifficulty=storyMode?(c.aiTier||'easy'):difficulty;
    const danger=dangerAt(c.x,c.y,2.1);
    const nearDanger=danger>=10;
    // Pequeno atraso de percepção, sorteado quando o perigo surge. Bots
    // não reagem no mesmo quadro em que a bomba entra no alcance visual.
    if(nearDanger&&c.aiThreatDelay==null)c.aiThreatDelay=BOT_TACTICS.reactionDelay(aiDifficulty)*(c.streamSkill?.reactionFactor||1);
    if(!nearDanger)c.aiThreatDelay=null;
    if(nearDanger)c.aiThreatDelay=Math.max(0,c.aiThreatDelay-dt);
    const readyToReact=nearDanger&&c.aiThreatDelay<=0;
    const pace=BOT_STAMINA.advance(c,dt,readyToReact);
    c.aiWait-=dt;
    if(pace.paused&&!readyToReact){c.aiGoal='pausa rápida';c.aiWait=0;return;}
    if(nearDanger&&!readyToReact){c.aiGoal='percebendo perigo';return;}
    // Corrige o bug da fuga turbo: antes o cronômetro era zerado em TODOS
    // os quadros perigosos, produzindo vários passos consecutivos instantâneos.
    if(readyToReact&&!streamMode)c.aiWait=0;
    if(c.aiWait>0)return;
    c.aiWait=c.step*STORY.slowdown(c,world.time)*pace.intervalFactor*(aiDifficulty==='hard'?1.08:aiDifficulty==='normal'?1.20:1.53)*(storyMode&&!c.boss&&!c.streamHero?STORY_COOP.thinkMultiplier(aiDifficulty):1);
    if(readyToReact){
      const escape=escapeRoute(c);
      if(escape){c.aiGoal='fugir';c.aiPlan=null;moveChar(c,...escape);return;}
    }
    if(world.time<(c.aiRetreatUntil||0)&&dangerAt(c.x,c.y,3.5)>0){
      const retreat=escapeRoute(c);
      if(retreat){c.aiGoal='retirar-se da própria bomba';c.aiPlan=null;moveChar(c,...retreat);return;}
    }
    const living=storyMode?STORY_COOP.opponentList(c,world.characters,storyPlayers):world.characters.filter(z=>z.alive&&z.id!==c.id&&(matchMode==='ffa'||z.team!==c.team));
    const storyHeroes=storyMode&&c.id>=storyPlayers?world.characters.slice(0,storyPlayers).filter(h=>h.alive):[];
    const botBattle=storyMode&&STORY_COOP.botsBattleOnly(world.characters,storyPlayers);
    const botRivals=botBattle?STORY_COOP.botBattleTargets(c,world.characters,storyPlayers):[];
    const observed=BOT_TACTICS.observe(c.aiOpponentState,c,living,world.bombs,world.time,aiDifficulty,c.streamHero?c.streamSkill.vision:undefined);
    c.aiOpponentState=observed.state;c.aiStance=observed.stance;
    const visible=c.streamSkill?observed.visibleRivals.filter(z=>Math.abs(z.x-c.x)+Math.abs(z.y-c.y)<=c.streamSkill.vision):observed.visibleRivals;
    // O objetivo é público: sentinelas e estrategistas podem disputá-lo, mas
    // nunca abandonam uma fuga urgente para capturar pontos.
    if(world.chaosExtreme&&danger<2&&OBJECTIVES.objectivePreference(c,world)){
      const step=OBJECTIVES.routeStep(world,c,{blocked:(x,y)=>!safeStep(x,y)||
        world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y)||!!STORY.CURSES[world.items.get(key(x,y))],
        danger:(x,y)=>dangerAt(x,y,1.6)});
      if(step?.arrived&&visible.every(z=>Math.abs(z.x-c.x)+Math.abs(z.y-c.y)>2)){c.aiGoal='defender núcleo';c.aiPlan=null;return;}
      if(step?.dir&&moveChar(c,...step.dir)){c.aiGoal='dominar núcleo';c.aiPlan=null;return;}
    }
    const closeEnemy=visible.filter(z=>Math.abs(z.x-c.x)+Math.abs(z.y-c.y)<=Math.max(2,c.range))
      .map(z=>({target:z,aligned:BOT_TACTICS.blastLine(world.tiles,c,z,STORY.bombRange(c,world.time))}))
      .filter(z=>z.aligned||!storyHeroes.length&&!botBattle&&Math.abs(z.target.x-c.x)+Math.abs(z.target.y-c.y)<=2);
    const hasBombSpace=()=>world.bombs.filter(b=>b.owner===c.id).length<STORY.bombLimit(c,world.time)&&STORY.bombReady(c,world.time);
    const ownBombs=world.bombs.filter(b=>b.owner===c.id).length;
    const canPlace=()=>danger<2&&hasBombSpace()&&canEscapeOwnBomb(c)&&world.time>=(c.aiNextBombTime||0)
      &&(!streamMode||STREAM_BALANCE?.canMove(c,world.time,STORY.slowdown(c,world.time)));
    function tryBomb(){
      if(!canPlace()||!placeBomb(c))return false;
      c.aiNextBombTime=world.time+BOT_TACTICS.bombCooldown(aiDifficulty)*(c.streamSkill?.cooldownFactor||1);
      c.aiRetreatUntil=world.time+1.7;
      return true;
    }
    // TikTok: ordem do chat ("bomba", "cima", "caçar"…) por alguns segundos — a fuga de perigo continua tendo prioridade.
    if(tiktokMode&&c.ttOrder){
      const o=c.ttOrder;
      if(world.time>o.until)c.ttOrder=null;
      else if(danger<2&&!STORY.confused(c,world.time)){
        if(o.kind==='bomb'){
          c.ttOrder=null;
          if(hasBombSpace()&&canEscapeOwnBomb(c)&&placeBomb(c)){c.aiRetreatUntil=world.time+1.7;c.aiGoal='bomba do chat';c.aiPlan=null;const e=escapeRoute(c);if(e)moveChar(c,...e);return;}
        }else{
          let tx=o.x,ty=o.y;
          if(o.kind==='hunt'){
            const prey=world.characters.find(z=>z.id===o.target&&z.alive&&z!==c)||living.slice().sort((a,b)=>Math.abs(a.x-c.x)+Math.abs(a.y-c.y)-Math.abs(b.x-c.x)-Math.abs(b.y-c.y))[0];
            if(prey){tx=prey.x;ty=prey.y;}else tx=null;
          }
          if(tx!=null){
            const dist=Math.abs(c.x-tx)+Math.abs(c.y-ty);
            if(o.kind!=='hunt'&&dist===0)c.ttOrder=null;
            else if(dist>(o.kind==='hunt'?2:0)){const d=ttStep(c,tx,ty);if(d&&moveChar(c,...d)){c.aiGoal=o.kind==='hunt'?'caçando':'seguindo o chat';c.aiPlan=null;return;}}
          }
        }
      }
    }
    if(closeEnemy.length&&canPlace()){
      const nearest=closeEnemy.sort((a,b)=>Number(b.aligned)-Number(a.aligned)||
        Math.abs(a.target.x-c.x)+Math.abs(a.target.y-c.y)-Math.abs(b.target.x-c.x)-Math.abs(b.target.y-c.y))[0];
      const attack=BOT_TACTICS.expectedAttack({difficulty:aiDifficulty,
        distance:Math.abs(nearest.target.x-c.x)+Math.abs(nearest.target.y-c.y),
        range:nearest.aligned?Math.max(2,c.range):2,aligned:nearest.aligned,
        aggression:observed.aggression,energy:pace.energy,ownBombs,canEscape:true,
        random:()=>OBJECTIVES.attackRoll(Math.random,world.chaosExtreme?c.aiRole:'balanced')/(c.streamHero?STREAM_HERO.FACTOR:1)});
      if((botBattle?true:storyHeroes.length?Math.random()<(c.boss?(c.streamBossTuning?.attackChance??.90):STORY_COOP.attackChance(aiDifficulty)):attack.attack)
         &&(!c.streamSkill||Math.random()<c.streamSkill.attackFactor)&&tryBomb()){
        c.aiGoal='pressionar adversário';c.aiPlan=null;
        const escape=escapeRoute(c);if(escape)moveChar(c,...escape);return;
      }
    }
    // Último herói caiu: os bots ignoram itens e passam a buscar outros bots
    // em todas as decisões. Uma bomba só é plantada se houver fuga segura.
    if(botBattle&&danger<2&&!STORY.confused(c,world.time)){
      const pursuit=STORY_COOP.huntStep(c,botRivals,{tiles:world.tiles,range:predictedBombRange(c),
        passable:(x,y)=>safeStep(x,y)&&!world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y)&&!STORY.CURSES[world.items.get(key(x,y))],
        danger:(x,y)=>dangerAt(x,y,1.6),history:c.aiPlan?.history||[],goal:'caçar bot'});
      if(pursuit?.dir&&moveChar(c,...pursuit.dir)){c.aiGoal='caçar bot';c.aiPlan=null;return;}
    }
    // Flanqueia para uma linha de bomba verdadeira, mas só ocupa posições
    // das quais consiga escapar. O iniciante vê menos manobras simultâneas.
    if(!botBattle&&visible.length&&danger<2&&!STORY.confused(c,world.time)&&
       Math.random()<(storyMode?(c.boss?(c.streamBossTuning?.flankChance??.55):STORY_COOP.flankChance(aiDifficulty)):OBJECTIVES.flankChance(aiDifficulty,world.chaosExtreme?c.aiRole:'balanced'))){
      const flank=BOT_DUEL.flankStep({tiles:world.tiles,actor:c,rivals:visible,
        range:predictedBombRange(c),maxVision:BOT_TACTICS.levels[aiDifficulty]?.vision||7,
        blocked:(x,y)=>!safeStep(x,y)||world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y)||!!STORY.CURSES[world.items.get(key(x,y))],
        danger:(x,y)=>dangerAt(x,y,1.6),history:c.aiPlan?.history||[],
        canEscapeAt:(x,y)=>!!escapeOwnBombPlan(c,x,y)});
      if(flank&&moveChar(c,...flank.dir)){
        c.aiGoal='preparar flanco';c.aiPlan=null;return;
      }
    }
    // Campanha: perseguição é prioritária enquanto o jogador estiver vivo.
    // Rotas só usam casas livres/seguras; se uma caixa bloquear o caminho,
    // o planejador convencional poderá tentar removê-la com uma bomba.
    if(storyHeroes.length&&Math.random()<(c.boss?(c.streamBossTuning?.pursuitChance??.95):STORY_COOP.pursuitChance(aiDifficulty))&&danger<2&&!STORY.confused(c,world.time)){
      const pursuit=STORY_COOP.huntStep(c,storyHeroes,{tiles:world.tiles,range:predictedBombRange(c),
        passable:(x,y)=>safeStep(x,y)&&!world.characters.some(z=>z!==c&&z.alive&&z.x===x&&z.y===y)&&!STORY.CURSES[world.items.get(key(x,y))],
        danger:(x,y)=>dangerAt(x,y,1.6),history:c.aiPlan?.history||[]});
      if(pursuit?.dir&&moveChar(c,...pursuit.dir)){c.aiGoal=pursuit.goal;c.aiPlan=null;return;}
    }
    // Duelo orgânico entre rivais: a cada decisão, às vezes troca exploração
    // por uma aproximação segura de qualquer oponente visível, inclusive bots.
    // Não atravessa caixas, chamas, bombas ou locais inacessíveis.
    if(botBattle&&botRivals.length&&danger<1){
      const pathToRival=STORY_COOP.duelStep(c,botRivals,{passable:safeStep,danger:(x,y)=>dangerAt(x,y,1.35)});
      if(pathToRival&&moveChar(c,...pathToRival)){
        c.aiGoal='duelar com rival';c.aiPlan=null;return;
      }
    }
    const safePrizeTile=(x,y)=>safeStep(x,y)&&!STORY.CURSES[world.items.get(key(x,y))];
    const plannerArgs={tiles:world.tiles,items:botBattle?new Map():world.items,characters:visible,character:c,
      difficulty:aiDifficulty,blocked:(x,y)=>!safePrizeTile(x,y),danger:(x,y)=>dangerAt(x,y,1.55),random:Math.random,plan:c.aiPlan,
      tactics:{stance:botBattle?'pressure':observed.stance}};
    let path=BOT_AI?.nextMove(plannerArgs);
    if(path?.action==='bomb'){
      c.aiGoal=path.goal;
      if(tryBomb()){
        c.aiPlan=null;const escape=escapeRoute(c);if(escape)moveChar(c,...escape);
      }else{
        // Durante a recarga não fica imóvel junto à caixa: reposiciona-se,
        // visita outro corredor ou procura um bônus em vez de repetir ataque.
        c.aiGoal='reposicionar';
        path=BOT_AI?.nextMove({...plannerArgs,avoidCrateAt:{x:c.x,y:c.y},plan:null,
          tactics:{stance:observed.stance==='pressure'?'balanced':observed.stance}});
      }
      // Se ainda não houver rota útil, cai no movimento de exploração seguro.
      if(path?.action==='bomb')path=null;
    }
    if(observed.stance==='pressure'&&visible.length&&(!path||['explorar','coletar poder'].includes(path.goal))){
      const flank=BOT_TACTICS.pressureStep({tiles:world.tiles,actor:c,rivals:visible,
        blocked:(x,y)=>!safePrizeTile(x,y),danger:(x,y)=>dangerAt(x,y,1.55),history:c.aiPlan?.history||[]});
      if(flank&&moveChar(c,...flank)){c.aiGoal='aproximar para duelo';c.aiPlan=null;return;}
    }
    if(path?.dir){
      c.aiGoal=path.goal;
      const fromX=c.x,fromY=c.y;
      if(moveChar(c,...path.dir)){
        c.aiPlan=BOT_AI.advancePlan(c.aiPlan,path,fromX,fromY);
        c.aiStuck=0;return;
      }
      c.aiStuck=(c.aiStuck||0)+1;
      if(c.aiStuck>=2)c.aiPlan=null;
    }
    const available=DIRS.filter(([dx,dy])=>safeStep(c.x+dx,c.y+dy)&&!STORY.CURSES[world.items.get(key(c.x+dx,c.y+dy))]&&dangerAt(c.x+dx,c.y+dy,1.4)<10);
    if(!available.length)return;
    const prior=c.prev;
    available.sort((a,b)=>{
      const cost=([dx,dy])=>{
        const nx=c.x+dx,ny=c.y+dy;
        return (prior&&prior[0]===nx&&prior[1]===ny?12:0)+dangerAt(nx,ny,1.8)*3+
          ((c.aiPlan?.history||[]).includes(key(nx,ny))?3:0);
      };
      return cost(a)-cost(b);
    });
    const previous=c.aiPlan||null;
    if(moveChar(c,...available[0])){
      c.aiGoal='explorar';
      c.aiPlan=BOT_AI.advancePlan(previous,{goal:'explorar',dir:available[0],target:null},c.prev?.[0]??c.x,c.prev?.[1]??c.y);
    }
  }
  function spawnParticles(x,y,color,count=12,force=1){
    count=Math.round(count*(economical()?.32:1));
    for(let i=0;i<count;i++)world.particles.push({x,y,vx:rand(-120,120)*force,vy:rand(-140,60)*force,ttl:rand(.22,.7),life:0,r:rand(2,6),color});
    const cap=economical()?55:280;if(world.particles.length>cap)world.particles.splice(0,world.particles.length-cap);
  }
  function explodePending(initial,terrain=world.tiles){
    const pending=[initial],exploded=new Set(),drops=[];
    while(pending.length){
      const b=pending.pop();if(exploded.has(b.id))continue;
      exploded.add(b.id);
      const flameExpires=world.time+FLAME_TIMING.duration();
      trace(b,(x,y,isCrate)=>{
        if(isCrate){
          if(world.tiles[y][x]===3){world.tiles[y][x]=2;spawnParticles(x*T+T/2,y*T+T/2,'#e0e9ff',5,.5);FX.emit('armor',x,y);}
          else {world.tiles[y][x]=0;world.crateGhosts.push({x,y,age:0,seed:Math.random()*4});if(world.crateGhosts.length>64)world.crateGhosts.shift();const hidden=world.hiddenItems.get(key(x,y));if(hidden)drops.push({x,y,type:hidden});world.hiddenItems.delete(key(x,y));spawnParticles(x*T+T/2,y*T+T/2,PALETTES[mapName].crateLight,7,.7);FX.emit('crate',x,y);}
        }
        // Caixas dissipam a explosão antes que o fogo alcance o jogador atrás.
        if(isCrate)return;
        world.items.delete(key(x,y));
        world.flames.push({x,y,expires:flameExpires,duration:flameExpires-world.time,owner:b.owner});
        for(const other of world.bombs)if(other.id!==b.id&&other.x===x&&other.y===y&&!exploded.has(other.id))pending.push(other);
      },terrain);
      shake=Math.max(shake,3);spawnParticles(b.x*T+T/2,b.y*T+T/2,'#ffb762',15,1.2);FX.emit('explode',b.x,b.y);
    }
    world.bombs=world.bombs.filter(b=>!exploded.has(b.id));
    for(const drop of drops)world.items.set(key(drop.x,drop.y),drop.type);
    playSfx('boom');
  }
  // Regra universal: personagens comuns caem ao primeiro contato sem escudo coletado. Chefões conservam HP.
  function damage(c,owner,hazardKind=null){
    if(!c.alive||world.time<c.invulnerableUntil)return;
    if(c.boss){
      if(owner===c.id)return; // O chefão não perde vida com as próprias bombas.
      const hit=STORY.hit(c,world.time);
      if(hit.accepted){FX.emit('shield',c.x,c.y,{actor:c.id});spawnParticles((c.x+.5)*T,(c.y+.5)*T,'#ffdc91',8,.5);updateBossHud();if(!hit.defeated){message(`👑 ${c.name}: ${c.hp}/${c.maxHp} corações`,1.2);return;}}
    }
    const attacker=world.characters.find(p=>p.id===owner);
    if(storyMode&&STORY_COOP.friendly(attacker,c,storyPlayers))return;
    if(matchMode!=='ffa'&&attacker&&attacker!==c&&attacker.team===c.team)return;
    if(c.shield>0){c.shield--;c.invulnerableUntil=world.time+1.15;FX.emit('shield',c.x,c.y,{actor:c.id});if(c.id===0)message('🛡 Seu escudo salvou você!');playSfx('shield');return;}
    if(!streamMode&&(c.id===0||storyMode&&storyPlayers===2&&c.id===1))showDeathCard(c,hazardKind?DEATH.chaos(hazardKind):DEATH.bomb(c,owner,world.characters));
    c.alive=false;c.ttKiller=owner??null;FX.emit('eliminate',c.x,c.y,{actor:c.id});spawnParticles((c.x+.5)*T,(c.y+.5)*T,c.color,20,1.5);
    const killer=world.characters.find(p=>p.id===owner);if(killer&&killer!==c){killer.kills=(killer.kills||0)+1;killer.score=(killer.score||0)+100;}
    c.eliminatedAt=world.time;
    if((storyMode&&owner<storyPlayers&&c.id>=storyPlayers||!storyMode&&owner===0&&c.id!==0)){addPoints(100);roundKills++;}
    if(c.id<storyPlayers&&storyMode)message(storyPlayers===2?`👁 ${c.name} caiu. O parceiro ainda pode lutar!`:'👁 Você foi eliminado. Assista até o final.',3);
  }
  function tick(dt){
    world.time+=dt;if(!storyMode)world.remaining=Math.max(0,world.remaining-dt);
    const player=world.characters[0];
    const intent=streamMode?null:movementIntent();
    if(intent&&player.alive&&world.time-player.lastMove>=GIMMICKS.stepTime(player,world.time)*STORY.slowdown(player,world.time)){
      const [dx,dy]=DIR_VEC[intent];
      player.facing=intent;
      if(moveChar(player,dx,dy))player.lastMove=world.time;
    }
    if(storyMode&&storyPlayers===2){
      const ally=world.characters[1],intent2=movementIntent2();
      if(ally?.alive&&intent2&&world.time-ally.lastMove>=GIMMICKS.stepTime(ally,world.time)*STORY.slowdown(ally,world.time)){
        const [dx,dy]=DIR_VEC[intent2];ally.facing=intent2;
        if(moveChar(ally,dx,dy))ally.lastMove=world.time;
      }
    }
    for(const c of world.characters)if(c.id>=(streamMode?0:(storyMode?storyPlayers:1))&&c.alive){
      botDecision(c,dt);
      if(c.boss&&world.time>=c.nextBossAttack&&(!streamMode||STREAM_BALANCE?.canMove(c,world.time,STORY.slowdown(c,world.time)))){
        c.nextBossAttack=world.time+c.bossAttack;
        if(world.bombs.filter(b=>b.owner===c.id).length<STORY.bombLimit(c,world.time)&&STORY.bombReady(c,world.time)&&!tileBomb(c.x,c.y)&&canEscapeOwnBomb(c)){
          if(placeBomb(c)){const escape=escapeRoute(c);if(escape)moveChar(c,...escape);}
        }
      }
    }
    for(const b of world.bombs)BOMBS.advance(b,dt,world.time);
    advanceSlidingBombs();
    const due=world.bombs.filter(b=>b.age>=b.fuse||world.flames.some(f=>f.x===b.x&&f.y===b.y));
    if(due.length){
      const blastTerrain=BLAST.snapshot(world.tiles);
      for(const b of due)if(world.bombs.includes(b))explodePending(b,blastTerrain);
    }
    world.flames=world.flames.filter(f=>f.expires>world.time);
    const started=storyMode?0:COLLAPSE.step(world,dt,(c,x,y)=>{
      if(c.id===0||storyMode&&storyPlayers===2&&c.id===1)showDeathCard(c,DEATH.storm(world.stormMode));
      c.alive=false;c.eliminatedAt=world.time;
      FX.emit('crush',x,y,{actor:c.id});
      spawnParticles((x+.5)*T,(y+.5)*T,c.color,6,.36);
      if(c.id===0)message('⚠ A arena alcançou seu personagem! Assista até o final.',3);
    },drop=>{
      if(world.time-(world.lastStormSoundAt??-100)<.30)return;
      world.lastStormSoundAt=world.time;
      if(drop.kind==='meteors'){
        spawnParticles((drop.x+.5)*T,(drop.y+.5)*T,'#ffc677',8,.4);playSfx('meteor');
      }else if(drop.kind==='lava')playSfx('lava');
      else playSfx('crate');
    });
    OBJECTIVES.step(world,dt,(c,earned)=>{
      if(c.id===0){addPoints(earned.points);message(`🔷 Núcleo dominado! +${earned.points} pontos`,2.2);playSfx('power');}
    });
    CHAOS.step(world,(c,kind)=>{
      const effect=CHAOS.resolve(c,kind,world.time,(victim,hazard)=>damage(victim,null,hazard));
      if(c.id===0&&effect==='slow')message('⚡ Descarga elétrica: lentidão por 2,6 segundos!',1.7);
    },Math.random,(kind,wave)=>{
      if(wave%2===1)message(({meteor:'☄️ Meteoros próximos!',lava:'🌋 Lava surgindo!',surge:'⚡ Zonas de energia!'})[kind],1.8);
      if(wave%2===1)playSfx('warning');
    });
    if(started){message(({blocks:'📦 Blocos! Saia das linhas sinalizadas.',meteors:'☄️ Meteoros! Atenção aos alvos no chão.',lava:'🌋 Lava subindo! Procure terreno mais alto.'})[world.stormMode]||'⚠ Arena fechando!',2.4);playSfx('warning');}
    for(const c of world.characters){
      if(!c.alive)continue;
      const flame=world.flames.find(f=>f.x===c.x&&f.y===c.y);if(flame)damage(c,flame.owner);
    }
    for(const p of world.particles){p.x+=p.vx*dt;p.y+=p.vy*dt;p.vy+=220*dt;p.life+=dt;}
    world.particles=world.particles.filter(p=>p.life<p.ttl);
    for(const ghost of world.crateGhosts)ghost.age+=dt;world.crateGhosts=world.crateGhosts.filter(g=>g.age<.45);
    for(const c of world.characters){
      const f=Math.min(1,Math.max(0,(world.time-c.moveStart)/c.moveDuration));
      const ease=f*f*(3-2*f);
      c.visualX=c.moveFromX+(c.x-c.moveFromX)*ease;c.visualY=c.moveFromY+(c.y-c.moveFromY)*ease;
    }
    shake*=Math.exp(-dt*15);
    const alive=world.characters.filter(c=>c.alive).length;
    if(alive!==world.lastAlive){world.lastAlive=alive;updateHud();}
    const teams=new Set(world.characters.filter(c=>c.alive).map(c=>c.team));
    const storyResult=storyMode?STORY_COOP.result(world.characters,storyPlayers):null;
    if(tiktokMode)ttMaintain();
    const ended=tiktokMode?false:storyMode?storyResult.finished:matchMode==='ffa'?alive<=1:teams.size<=1;
    if(ended){
      const resolved=COLLAPSE.resolveWinner(world.characters,matchMode);
      const winner=resolved.winner||world.characters.find(c=>c.team===resolved.winnerTeam);
      const won=storyMode?storyResult.won:matchMode==='ffa'?resolved.winner?.id===player.id:resolved.winnerTeam===player.team;
      finishRound(Boolean(won),winner);
      return;
    }
    if(!streamMode&&!(storyMode&&storyPlayers===2&&world.characters[1]?.alive)&&!player.alive&&phase==='playing'){
      phase='spectating';held=[];touchDir=null;
      $('spectatorBar').hidden=false;document.body.classList.add('is-spectating');
      cycleSpectator(1);
      message('👁 Assista aos sobreviventes. Q/E ou ◀/▶ para alternar; SAIR para abandonar.',4);
    }
    if(phase==='spectating'&&!world.characters.some(c=>c.alive&&c.id===spectatorTargetId))cycleSpectator(1);
    if(streamMode&&world.time>=streamRoundTimeLimit&&phase==='playing'){
      const ranked=world.characters.slice().sort((a,b)=>Number(b.alive)-Number(a.alive)||(b.kills||0)-(a.kills||0)||(b.score||0)-(a.score||0));
      finishRound(storyMode?false:ranked[0]?.id===0,ranked[0]||null);return;
    }
    updateHud();
  }
  function visibleTiles(){
    return {x0:Math.max(0,Math.floor(camera.x/T)-1),y0:Math.max(0,Math.floor(camera.y/T)-1),
      x1:Math.min(COLS-1,Math.ceil((camera.x+W/camera.zoom)/T)+1),
      y1:Math.min(ROWS-1,Math.ceil((camera.y+H/camera.zoom)/T)+1)};
  }
  // Chão fixo pintado somente ao mudar o cenário (1200×816, uma tela por vez).
  // Os adornos são determinísticos e não usam imagens externas nem novas partículas.
  function terrainMotif(c,map,x,y,p){
    const px=x*T,py=y*T;
    c.save();c.globalAlpha=.36;c.lineWidth=1.7;
    if(map==='forest'){
      c.fillStyle=p.leaf;c.beginPath();c.ellipse(px+15,py+15,5,2.8,-.7,0,Math.PI*2);c.fill();
      c.beginPath();c.ellipse(px+33,py+30,3,1.8,.7,0,Math.PI*2);c.fill();
    }else if(map==='desert'){
      c.strokeStyle='#ffe1a6';c.beginPath();c.arc(px+21,py+25,12,.35,2.7);c.stroke();
      c.fillStyle='#f8c884';c.fillRect(px+9,py+12,3,2);
    }else if(map==='frost'){
      c.strokeStyle='#daf8ff';c.beginPath();c.moveTo(px+24,py+15);c.lineTo(px+24,py+31);
      c.moveTo(px+16,py+23);c.lineTo(px+32,py+23);c.moveTo(px+18,py+17);c.lineTo(px+30,py+29);c.stroke();
    }else if(map==='volcano'){
      c.strokeStyle='#ff8755';c.lineWidth=2.6;c.beginPath();c.moveTo(px+7,py+8);c.lineTo(px+19,py+15);c.lineTo(px+16,py+27);c.lineTo(px+33,py+37);c.stroke();
      c.fillStyle='#f8b26d';c.fillRect(px+17,py+14,3,3);
    }else if(map==='ruins'){
      c.strokeStyle='#cad2b4';c.beginPath();c.moveTo(px+12,py+12);c.lineTo(px+36,py+12);c.lineTo(px+36,py+35);c.lineTo(px+12,py+35);c.closePath();c.stroke();
      c.beginPath();c.moveTo(px+12,py+23);c.lineTo(px+26,py+23);c.lineTo(px+26,py+35);c.stroke();
    }else if(map==='neon'){
      c.strokeStyle='#a985ff';c.beginPath();c.moveTo(px+7,py+15);c.lineTo(px+23,py+15);c.lineTo(px+23,py+33);c.lineTo(px+40,py+33);c.stroke();
      c.fillStyle='#6df7e1';c.fillRect(px+20,py+12,6,6);c.fillRect(px+37,py+30,5,5);
    }else if(map==='amazonia'){
      // Folhas grandes, veios e pequenos igarapés — Norte.
      c.fillStyle='#87d8a4';c.beginPath();c.ellipse(px+19,py+20,10,5,-.6,0,Math.PI*2);c.ellipse(px+30,py+32,8,4,.7,0,Math.PI*2);c.fill();
      c.strokeStyle='#3d9889';c.beginPath();c.moveTo(px+13,py+24);c.lineTo(px+25,py+16);c.moveTo(px+25,py+29);c.lineTo(px+34,py+35);c.stroke();
    }else if(map==='caatinga'){
      // Cacto estilizado, terra seca e pedras — Nordeste.
      c.strokeStyle='#557b4d';c.lineWidth=3;c.beginPath();c.moveTo(px+24,py+35);c.lineTo(px+24,py+14);c.moveTo(px+24,py+26);c.quadraticCurveTo(px+14,py+28,px+15,py+17);c.moveTo(px+24,py+22);c.quadraticCurveTo(px+32,py+24,px+33,py+14);c.stroke();
      c.fillStyle='#edd0a0';c.fillRect(px+8,py+37,7,2);
    }else if(map==='cerrado'){
      // Árvore de copa larga e capim — Centro-Oeste.
      c.strokeStyle='#c6a971';c.lineWidth=2.6;c.beginPath();c.moveTo(px+23,py+36);c.lineTo(px+23,py+24);c.stroke();
      c.fillStyle='#abc568';c.beginPath();c.ellipse(px+23,py+19,14,7,0,0,Math.PI*2);c.fill();
      c.strokeStyle='#d9cc86';c.beginPath();c.moveTo(px+7,py+38);c.lineTo(px+11,py+33);c.moveTo(px+35,py+39);c.lineTo(px+40,py+33);c.stroke();
    }else if(map==='pantanal'){
      // Ondulações e vitória-régia simplificada — Centro-Oeste.
      c.strokeStyle='#9fe3db';c.beginPath();c.arc(px+22,py+29,13,.2,Math.PI*1.7);c.stroke();
      c.fillStyle='#9ce1a2';c.beginPath();c.arc(px+22,py+29,8,.2,Math.PI*1.88);c.lineTo(px+22,py+29);c.fill();
    }else if(map==='mataatlantica'){
      // Bromélia e trepadeiras — Mata Atlântica.
      c.strokeStyle='#a9e0a6';c.beginPath();c.moveTo(px+12,py+37);c.quadraticCurveTo(px+10,py+22,px+18,py+14);c.moveTo(px+34,py+38);c.quadraticCurveTo(px+36,py+19,px+25,py+12);c.stroke();
      c.fillStyle='#e1acbd';c.beginPath();c.ellipse(px+24,py+28,5,8,.6,0,Math.PI*2);c.fill();
    }else if(map==='pampas'){
      // Campo e tufos de gramíneas — Sul.
      c.strokeStyle='#e8e4a8';c.lineWidth=2;c.beginPath();
      for(const xoff of [12,23,35]){c.moveTo(px+xoff,py+35);c.lineTo(px+xoff-3,py+21);c.moveTo(px+xoff,py+35);c.lineTo(px+xoff+4,py+23);}c.stroke();
    }
    c.restore();
  }
  function drawGround(p){
    const cacheKey=mapName+':'+(storyMode?storyStage:'normal')+':'+(economical()?'low':'full');
    if(!floorCache||floorCacheMap!==cacheKey){
      const qualityScale=economical()?.65:1;
      floorCache=document.createElement('canvas');floorCache.width=Math.round(W*qualityScale);floorCache.height=Math.round(H*qualityScale);
      const floorCtx=floorCache.getContext('2d',{alpha:false});
      floorCtx.setTransform(qualityScale,0,0,qualityScale,0,0);
      floorCtx.fillStyle=p.floor;floorCtx.fillRect(0,0,W,H);
      for(let y=0;y<ROWS;y++)for(let x=0;x<COLS;x++){
        const px=x*T,py=y*T;
        floorCtx.fillStyle=(x+y)%2?p.floor2:p.floor;floorCtx.fillRect(px,py,T,T);
        floorCtx.strokeStyle=p.line;floorCtx.globalAlpha=.19;floorCtx.strokeRect(px+.5,py+.5,T-1,T-1);floorCtx.globalAlpha=1;
        if(storyMode&&world?.storyScenery?.has(key(x,y))){
          const theme=STORY.regionFor(storyStage).id;
          const backdrop={beach:['#06618b','#118aae'],mangrove:['#143a3b','#265750'],canyon:['#472e3c','#65414a'],desert:['#c38a59','#d8a575'],mountain:['#d7f0fa','#90bad0'],volcano:['#301e2c','#6b302f']}[theme]||['#18394a','#2b5365'];
          floorCtx.fillStyle=(x+y)%2?backdrop[0]:backdrop[1];floorCtx.fillRect(px,py,T,T);
          floorCtx.globalAlpha=.26;
          if(theme==='beach'){
            floorCtx.strokeStyle='#bdfaff';floorCtx.lineWidth=2;
            for(let i=0;i<2;i++){floorCtx.beginPath();floorCtx.arc(px+T*.5,py+T*(.25+i*.45),9,0.1,Math.PI-.1);floorCtx.stroke();}
          }else if(theme==='mangrove'){
            floorCtx.fillStyle='#488b64';floorCtx.beginPath();floorCtx.arc(px+17,py+22,15,0,Math.PI*2);floorCtx.arc(px+34,py+15,10,0,Math.PI*2);floorCtx.fill();
          }else if(theme==='canyon'){
            floorCtx.strokeStyle='#f49a70';floorCtx.lineWidth=3;floorCtx.beginPath();floorCtx.moveTo(px+10,py);floorCtx.lineTo(px+18,py+15);floorCtx.lineTo(px+14,py+35);floorCtx.lineTo(px+31,py+T);floorCtx.stroke();
          }else if(theme==='desert'){
            floorCtx.strokeStyle='#fff2b6';floorCtx.lineWidth=2.5;floorCtx.beginPath();floorCtx.arc(px+25,py+27,17,Math.PI*1.1,Math.PI*1.9);floorCtx.stroke();
          }else if(theme==='mountain'){
            floorCtx.fillStyle='#fff';floorCtx.beginPath();floorCtx.moveTo(px,py+T);floorCtx.lineTo(px+21,py+8);floorCtx.lineTo(px+T,py+T);floorCtx.closePath();floorCtx.fill();
          }else if(theme==='volcano'){
            floorCtx.strokeStyle='#ff9147';floorCtx.lineWidth=7;floorCtx.beginPath();floorCtx.moveTo(px+5,py+T);floorCtx.quadraticCurveTo(px+20,py+19,px+40,py);floorCtx.stroke();
          }
          floorCtx.globalAlpha=1;
        }else if((x*13+y*19)%9===0)terrainMotif(floorCtx,mapName,x,y,p);
      }
      floorCacheMap=cacheKey;
    }
    ctx.drawImage(floorCache,0,0,W,H);
  }
  function drawAmbience(t){
    // Apenas células visíveis; no modo econômico, menos pontos e sem movimentos complexos.
    const {x0,y0,x1,y1}=visibleTiles();
    const particles=VISUALS.ambientPoints(mapName,x0,y0,x1,y1,t,economical());
    ctx.save();
    for(const q of particles){
      const px=q.x*T,py=q.y*T;ctx.globalAlpha=q.alpha;
      if(['forest','ruins','amazonia','cerrado','mataatlantica','pampas'].includes(mapName)){
        ctx.fillStyle=mapName==='ruins'?'#daefbf':'#b2ffcb';ctx.fillRect(px,py,q.size*2,q.size);
      }else if(['desert','volcano','caatinga'].includes(mapName)){
        ctx.fillStyle=mapName==='volcano'?'#ffc179':'#ffdc9d';ctx.fillRect(px,py,q.size*1.5,q.size*1.5);
      }else if(mapName==='neon'){
        ctx.fillStyle='#7de9ff';ctx.fillRect(px-1.5,py-1.5,q.size*2,q.size*2);
      }else{
        ctx.strokeStyle='#e4fbff';ctx.lineWidth=1.2;ctx.beginPath();ctx.moveTo(px-q.size,py);ctx.lineTo(px+q.size,py);ctx.moveTo(px,py-q.size);ctx.lineTo(px,py+q.size);ctx.stroke();
      }
    }
    ctx.restore();
  }
  function updateDanger(t){
    if(!world)return;
    // Avoid rebuilding the complete warning map on every animation frame.
    if(world.time-threatCacheAt>=.12||world.time<threatCacheAt){
      threatCache=VISUALS.forecastBombs(world.tiles,world.bombs,1.0,world.time);
      threatCacheAt=world.time;
    }
    const pill=$('dangerPill');
    pill.hidden=true; // sem indicadores vermelhos antes da explosão
    const live=phase==='playing'||phase==='spectating'||phase==='online-playing'||phase==='online-spectating';
    const player=onlineMode?world.characters.find(c=>c.netId===(phase==='online-spectating'?spectatorTargetId:onlinePlayerId)):world.characters[0];
    const threat=live?VISUALS.dangerNear(world.tiles,world.bombs,player,world.flames,1.0,threatCache):{level:0};
    const stormThreat=live&&player&&world.remaining<102&&!isStorm(player.x,player.y)&&isStorm(player.x,player.y,Math.min(7,world.stormRing+1,Math.floor((ROWS-3)/2)));
    const label=threat.level>=2?'💣 SAIA DA EXPLOSÃO!':threat.level===1?'⚠ Bomba próxima':stormThreat?'🌪️ Zona vai fechar!':'';
    if(label!==lastDangerLabel)lastDangerLabel=label;
    pill.hidden=true;pill.classList.remove('urgent');
  }
  function drawDangerTiles(t){
    if(!threatCache.size)return;
    const {x0,y0,x1,y1}=visibleTiles();
    ctx.save();
    const pulse=.6+.4*Math.sin(t*9);
    for(const [xy,seconds] of threatCache){
      const [x,y]=xy.split(',').map(Number);
      if(x<x0||x>x1||y<y0||y>y1)continue;
      const critical=seconds<.58;
      ctx.fillStyle=critical?`rgba(255,80,60,${.13+.17*pulse})`:`rgba(255,198,93,${.08+.07*pulse})`;
      ctx.fillRect(x*T+3,y*T+3,T-6,T-6);
      ctx.strokeStyle=critical?'#ffb29acc':'#ffd38aab';ctx.lineWidth=critical?2.5:1.5;
      ctx.strokeRect(x*T+4,y*T+4,T-8,T-8);
      if(critical&&!economical()){
        ctx.strokeStyle='#fff1c3aa';ctx.lineWidth=1.7;ctx.beginPath();ctx.moveTo(x*T+14,y*T+14);ctx.lineTo(x*T+T-14,y*T+T-14);ctx.moveTo(x*T+T-14,y*T+14);ctx.lineTo(x*T+14,y*T+T-14);ctx.stroke();
      }
    }
    ctx.restore();
  }
  function drawWall(x,y,p){
    const xx=x*T,yy=y*T;fillRound(xx+2,yy+6,T-4,T-7,8,'#071d2b7b');
    fillRound(xx+2,yy+2,T-4,T-7,8,p.wall);fillRound(xx+4,yy+3,T-8,13,5,p.wallTop);
    ctx.globalAlpha=.28;fillRound(xx+7,yy+22,T-14,4,2,'#0e3445');ctx.globalAlpha=1;
    circle(xx+10,yy+11,2,'#e8f5da70');circle(xx+T-10,yy+T-13,2,'#15334450');
  }
  function drawCrate(x,y,p,armored=false){
    const xx=x*T,yy=y*T;fillRound(xx+4,yy+8,T-7,T-10,6,'#10202e90');
    fillRound(xx+4,yy+4,T-8,T-10,6,p.crate);
    ctx.strokeStyle=p.crateLight;ctx.lineWidth=4;ctx.strokeRect(xx+10,yy+10,T-20,T-20);
    ctx.beginPath();ctx.moveTo(xx+12,yy+12);ctx.lineTo(xx+T-12,yy+T-12);ctx.moveTo(xx+T-12,yy+12);ctx.lineTo(xx+12,yy+T-12);ctx.stroke();
    circle(xx+11,yy+11,2,'#4d403c');circle(xx+T-11,yy+T-11,2,'#4d403c');
    fillRound(xx+7,yy+5,T-14,4,2,'#ffe0a44a');
    if(armored){
      ctx.strokeStyle='#a6dafa';ctx.lineWidth=4;ctx.strokeRect(xx+7,yy+7,T-14,T-14);
      fillRound(xx+16,yy+16,16,16,4,'#5d83a8');circle(xx+24,yy+24,4,'#deeeff');
    }
    // Extra wood grain and metal rivets help distinguish crates from permanent blocks.
    if(!economical()){ctx.strokeStyle='#ffe0b24a';ctx.lineWidth=1.5;
      for(let j=0;j<2;j++){ctx.beginPath();ctx.moveTo(xx+8,yy+18+j*12);ctx.lineTo(xx+T-8,yy+16+j*12);ctx.stroke();}
      circle(xx+T-10,yy+10,2,'#4d403c');circle(xx+10,yy+T-13,2,'#4d403c');}
  }
  function drawCrystal(x,y){
    const cx=(x+.5)*T,cy=(y+.5)*T;
    fillRound(x*T+3,y*T+7,T-6,T-8,8,'#0b2944');
    ctx.fillStyle='#4b83ac';ctx.beginPath();ctx.moveTo(cx,cy-18);ctx.lineTo(cx+18,cy-5);ctx.lineTo(cx+13,cy+17);ctx.lineTo(cx-13,cy+17);ctx.lineTo(cx-18,cy-5);ctx.closePath();ctx.fill();
    ctx.strokeStyle='#c3f2ff';ctx.lineWidth=2;ctx.stroke();ctx.beginPath();ctx.moveTo(cx,cy-18);ctx.lineTo(cx,cy+15);ctx.moveTo(cx,cy-18);ctx.lineTo(cx-17,cy-5);ctx.stroke();
  }
  function drawPortals(t){
    for(const portal of world.portals||[]){
      if(world.tiles[portal.y]?.[portal.x]===5)continue;
      const cx=(portal.x+.5)*T,cy=(portal.y+.5)*T;
      const tint=portal.channel===0?'#8df0ff':'#eeb3ff';
      const pulse=Math.sin(t*4+portal.x)*2;
      ctx.save();ctx.translate(cx,cy);
      circle(0,8,20,'#051d345e');circle(0,0,18,'#173d65');
      ctx.strokeStyle=tint;ctx.lineWidth=2.5;ctx.beginPath();ctx.ellipse(0,0,14+pulse,7+pulse/2,t*.8,0,Math.PI*2);ctx.stroke();
      ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-2,7+pulse/2,-t*2,-t*2+Math.PI*1.5);ctx.stroke();
      circle(0,0,3,'#fff4e8');
      if(!economical()){ctx.globalAlpha=.28;circle(0,0,23+pulse,tint);}
      ctx.restore();
    }
  }
  function drawCrateDebris(){
    if(economical())return;
    for(const g of world.crateGhosts||[]){
      const fade=Math.max(0,1-g.age/.45),cx=(g.x+.5)*T,cy=(g.y+.5)*T;
      ctx.save();ctx.globalAlpha=fade;ctx.translate(cx,cy);
      for(let i=0;i<5;i++){const a=i*1.256+g.seed,r=8+g.age*48;ctx.save();ctx.translate(Math.cos(a)*r,Math.sin(a)*r-g.age*26);ctx.rotate(a+g.age*7);ctx.fillStyle=i%2?'#e3ac78':'#9c654d';ctx.fillRect(-4,-3,8,6);ctx.restore();}
      ctx.restore();
    }
  }
  function drawItem(x,y,type,t){
    // A prévia da loja e os coletáveis usam a mesma arte e semântica visual.
    window.BoomArenaPickupArt.draw(ctx,(x+.5)*T,(y+.5)*T+Math.sin(t*5+x)*2,type,t,1);
  }
  function drawBomb(b,t){
    const x=((b.visualX??b.x)+.5)*T,y=((b.visualY??b.y)+.5)*T,beat=1+Math.sin(t*16)*.055;
    ctx.save();ctx.translate(x,y);ctx.scale(beat,beat);
    if(b.dx||b.dy){ctx.strokeStyle='#f1dba78c';ctx.lineWidth=5;ctx.lineCap='round';ctx.beginPath();ctx.moveTo(-b.dx*32,-b.dy*32);ctx.lineTo(-b.dx*16,-b.dy*16);ctx.stroke();}
    const bombType=BOMBS.TYPES[BOMBS.normalize(b.style)],type=BOMBS.normalize(b.style);
    circle(1,9,17,'#09212a78');
    if(type==='titan'){
      fillRound(-17,-17,34,34,9,bombType.color);
      fillRound(-13,-13,26,26,7,'#623e9b');
      ctx.strokeStyle=bombType.light;ctx.lineWidth=2;ctx.strokeRect(-11,-11,22,22);
    }else{
      circle(0,0,type==='spark'?16:18,bombType.color);
      circle(-5,-7,6,type==='flare'?'#ffd98f':type==='spark'?'#80ddf9':'#315a79');
    }
    ctx.save();ctx.textAlign='center';ctx.textBaseline='middle';ctx.font='bold 21px system-ui';ctx.fillStyle=bombType.light;ctx.fillText(bombType.icon,0,2);ctx.restore();
    fillRound(-3,-21,9,9,2,'#a6b2bb');ctx.strokeStyle='#eeb46f';ctx.lineWidth=3;ctx.beginPath();ctx.moveTo(1,-19);ctx.quadraticCurveTo(12,-24,9,-29);ctx.stroke();circle(10,-28,3.5,b.age>1.2?'#ff695d':'#ffcf69');
    if(b.age>1.35){circle(11,-28,6,'#ff803954');}
    // Sem números ou progresso circular: somente um pequeno floco identifica o congelamento.
    if(BOMBS.freezeRemaining(b,world.time)>0){ctx.font='bold 18px system-ui';ctx.textAlign='center';ctx.fillStyle='#d5f7ff';ctx.fillText('❄',15,-13);}
    ctx.restore();
  }
  function drawFlame(f,t,flameCells){
    const x=f.x*T,y=f.y*T,cx=x+T/2,cy=y+T/2;
    const life=Math.min(1,Math.max(0,(f.expires-world.time)/(f.duration||.48)));
    const has=(dx,dy)=>flameCells.has(key(f.x+dx,f.y+dy));
    const left=has(-1,0),right=has(1,0),up=has(0,-1),down=has(0,1);
    const horizontal=left||right,vertical=up||down;
    const pulse=.90+.1*Math.sin(t*19+f.x*.3+f.y*.4);
    ctx.save();ctx.globalAlpha=Math.min(1,.45+life*1.4);
    // Faixas contínuas alcançam as bordas da célula para unir as chamas.
    const gradient=ctx.createRadialGradient(cx,cy,4,cx,cy,35);
    gradient.addColorStop(0,'#fff7bb');gradient.addColorStop(.28,'#ffce68');gradient.addColorStop(.66,'#ff822d');gradient.addColorStop(1,'#ed4215');
    ctx.fillStyle='#f76b22';ctx.fillRect(x,y,T,T);
    ctx.fillStyle='#ffb440';
    if(horizontal)ctx.fillRect(x,cy-16*pulse,T,32*pulse);
    if(vertical)ctx.fillRect(cx-16*pulse,y,32*pulse,T);
    if(!horizontal&&!vertical){ctx.beginPath();ctx.ellipse(cx,cy,23,23,0,0,Math.PI*2);ctx.fill();}
    // Núcleo claro da explosão, contínuo inclusive nas cruzes e curvas.
    ctx.fillStyle='#ffe6a0';
    if(horizontal)ctx.fillRect(x,cy-7*pulse,T,14*pulse);
    if(vertical)ctx.fillRect(cx-7*pulse,y,14*pulse,T);
    ctx.fillStyle=gradient;ctx.globalAlpha*=.45;ctx.fillRect(x,y,T,T);
    if(!economical()){
      ctx.globalCompositeOperation='lighter';
      ctx.globalAlpha=.18+.18*life;
      for(let i=0;i<2;i++){
        const a=t*9+i*2.3+f.x*1.3+f.y;
        circle(cx+Math.sin(a)*18,cy+Math.cos(a*1.2)*15,3,'#fff0c0');
      }
    }
    ctx.restore();
  }
  function drawStepTrail(x,y,c,visual,t){
    if(!visual.trail||!c.alive)return;
    PLAYER_ART?.trail(ctx,{x,y,time:t,facing:c.facing,stepWave:visual.stepWave,style:c.trail||'normal',animal:c.animal,quality:graphicsQuality,reduced:matchMedia('(prefers-reduced-motion: reduce)').matches});
  }
  function drawPlayerHalo(x,y,c,me,t){
    if(!me||!c.alive)return;
    ctx.save();ctx.strokeStyle='#ffed95';ctx.lineWidth=2.1;ctx.globalAlpha=.65+.2*Math.sin(t*3.5);
    ctx.beginPath();ctx.ellipse(x,y+17,19,8,0,0,Math.PI*2);ctx.stroke();
    ctx.restore();
  }
  function drawBotStamina(c,x,y){
    if((onlineMode&&!c.bot)||(!onlineMode&&c.id===0)||!c.alive||!c.stamina)return;
    const energy=Math.max(0,Math.min(100,c.stamina.energy));
    const w=25,h=3,top=y+23;
    ctx.fillStyle='#0b1b28aa';ctx.fillRect(x-w/2-1,top-1,w+2,h+2);
    ctx.fillStyle=c.aiMoveMode==='pause'?'#ffcf7b':c.aiMoveMode==='run'?'#80eec8':'#9ec8f0';
    ctx.fillRect(x-w/2,top,w*energy/100,h);
  }
  function drawAnimal(c,t){
    const actor=onlineMode?c.netId:c.id;
    const pose=FX.pose(actor);
    if(!c.alive&&pose?.kind!=='eliminate'&&pose?.kind!=='crush')return;
    const moving=(t<(c.walkUntil||0))||Math.abs(c.x-c.visualX)+Math.abs(c.y-c.visualY)>.018;
    const reducedArt=matchMedia('(prefers-reduced-motion: reduce)').matches;
    const transition=CHARACTER_ANIM?.step(actor,moving,t,{reduced:reducedArt,quality:graphicsQuality})||{energy:moving?1:0,settle:0,phase:moving?'walking':'idle'};
    const visual=MOTION.motion(t,c,moving||transition.energy>.16,graphicsQuality,reducedArt);
    // Blend visual walk cycles into idle rather than snapping; positions and hitboxes are untouched.
    const intensity=Math.min(1,Math.max(0,transition.energy));
    visual.bob=reducedArt?0:visual.bob*intensity+(1-intensity)*(-.48*Math.sin(t*2.7+(c.id||0))); 
    visual.tilt*=intensity;
    visual.scaleX=1+(visual.scaleX-1)*intensity;
    visual.scaleY=1+(visual.scaleY-1)*intensity;
    visual.trail=Boolean(visual.trail&&intensity>.5&&moving);
    if(intensity<.20)visual.frame=0;
    const x=(c.visualX+.5)*T,y=(c.visualY+.5)*T+visual.bob+transition.settle*1.8;
    const {bounce,tilt,scale,opacity:alpha}=MOTION.actionMotion(pose,c.animal,reducedArt,graphicsQuality);
    const winning=pose?.kind==='victory'?window.BoomArenaCharacterAnimation?.celebrate(c.animal,t,reducedArt,graphicsQuality):null;
    // Soft ground shadow reacts to jumps, without affecting collision coordinates.
    ctx.save();ctx.translate(x,y+18);ctx.scale(1,.3);
    const shadow=economical()?null:ctx.createRadialGradient(0,0,1,0,0,27);
    if(shadow){shadow.addColorStop(0,'#041a28a0');shadow.addColorStop(1,'#041a2800');}
    ctx.fillStyle=shadow||'#041a2855';
    ctx.beginPath();ctx.arc(0,0,27+(bounce<0?bounce*.25:0),0,Math.PI*2);ctx.fill();ctx.restore();
    const me=tiktokMode?false:onlineMode?c.netId===onlinePlayerId:c.id===0;
    drawStepTrail(x,y,c,visual,t);
    const mountPose=pose?.kind==='victory'?'victory':pose?.kind==='dash'?'dash':pose?.kind==='plant'?'plant':'idle';
    const mounted=Boolean(c.alive&&c.mount&&c.mount!=='none');
    const riderOffset=mounted?(MOUNT_ART?.riderOffsetY(c.mount,t,moving,mountPose,graphicsQuality,reducedArt)||0):0;
    const riderScale=mounted?.91:1;
    if(mounted){ctx.save();ctx.translate(x,y);MOUNT_ART?.draw(ctx,{mount:c.mount,time:t,moving,facing:c.facing,pose:mountPose,quality:graphicsQuality,reduced:reducedArt});ctx.restore();}
    drawPlayerHalo(x,y,c,me,t);
    if(matchMode!=='ffa'&&c.team!==null){ctx.strokeStyle=c.team===0?'#ffd779':'#86bfff';ctx.lineWidth=3;ctx.beginPath();ctx.ellipse(x,y+15,18,7,0,0,Math.PI*2);ctx.stroke();}
    const protectedNow=world.time<c.invulnerableUntil;
    const species=SPECIES.includes(c.animal)?c.animal:'hamster',coat=SKIN_COLORS[c.skin]||c.color;
    // The sprite sheet contains four directions and four frames per direction.
    // Network updates keep the last facing direction; local bots update it when walking.
    const spriteFrame=PLAYER_ART?.spriteFrame(t,species,visual.frame,pose,reducedArt)??visual.frame;
    const threatened=window.BoomArenaCharacterAnimation?.inDanger(world,c.x,c.y)||false;
    const facing=c.facing||'down';
    if(c.boss&&storyMode&&BOSS_ART){
      ctx.save();ctx.translate(x,y+bounce);ctx.scale(1.34,1.34);
      if(protectedNow){ctx.strokeStyle='#ffe0a0';ctx.lineWidth=2;ctx.beginPath();ctx.arc(0,-10,35,0,Math.PI*2);ctx.stroke();}
      BOSS_ART.draw(ctx,c.monster||'crab',t,facing,c.hp<c.maxHp,{
        moving,intensity,reduced:reducedArt,quality:graphicsQuality,
        hp:c.hp,maxHp:c.maxHp,shield:protectedNow||c.shield>0,
        attacking:world.time>(c.nextBossAttack||0)-(c.bossAttack||3.5)*.22
      });
      ctx.restore();return;
    }
    const curses=STORY.activeCurses?STORY.activeCurses(c,world.time):[];
    if(world.time<(c.shockUntil||0)){ctx.save();ctx.font='bold 16px system-ui';ctx.textAlign='center';ctx.fillStyle='#8af0ff';ctx.fillText('⚡',x,y-(curses.length?64:48));ctx.restore();}
    if(curses.length){
      ctx.save();ctx.font='bold 16px system-ui';ctx.textAlign='center';
      curses.forEach((id,index)=>{
        const meta=STORY.CURSES?.[id]||{icon:'☠',color:'#f7c7ff'};
        ctx.fillStyle=meta.color||'#f7c7ff';ctx.fillText(meta.icon||'☠',x+(index-(curses.length-1)/2)*16,y-48);
      });
      ctx.restore();
    }
    if(species==='mascot'){
      ctx.save();ctx.translate(x+(winning?.dx||0),y+bounce+riderOffset+(winning?.dy||0));ctx.rotate(tilt+visual.tilt+(winning?.tilt||0));ctx.scale(scale*visual.scaleX,scale*visual.scaleY);ctx.scale(riderScale,riderScale);ctx.globalAlpha=alpha;
      if(protectedNow){ctx.strokeStyle='#ffee99';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-3,25,0,Math.PI*2);ctx.stroke();}
      if(c.shield){ctx.strokeStyle='#6affdf';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-3,27,0,Math.PI*2);ctx.stroke();}
      ctx.save();ctx.filter=CATALOG?.FILTER_SKIN(c.skin)||'none';MASCOTS.draw(ctx,c.mascotParts,CATALOG?.BASE_SKIN(c.skin)||c.skin||'classic',facing,visual.frame,t);ctx.restore();PLAYER_ART?.front(ctx,{animal:'mascot',accessory:c.accessory||'none',facing,time:t,pose,moving:intensity>.35,reduced:reducedArt,quality:graphicsQuality});ctx.restore();
      if(!tiktokMode&&(me||world.time<8)){ctx.font='bold 10px system-ui';ctx.textAlign='center';fillRound(x-43,y+bounce+riderOffset-59,86,16,5,me?'#244a46ee':'#21354bee');ctx.fillStyle='#f8f8e8';ctx.fillText(c.name,x,y+bounce+riderOffset-47);}
      drawBotStamina(c,x,y);return;
    }
    // V3 renderer is entirely visual: same coordinates, powers and authoritative server state.
    if(HERO_V3?.enabled()&&graphicsQuality!=='low'){
      ctx.save();ctx.translate(x+(winning?.dx||0),y+bounce+riderOffset+(winning?.dy||0));
      ctx.rotate(tilt+visual.tilt+(winning?.tilt||0));
      ctx.scale(scale*visual.scaleX*(winning?.scaleX||1),scale*visual.scaleY*(winning?.scaleY||1));
      ctx.scale(riderScale,riderScale);ctx.globalAlpha=alpha;
      if(protectedNow){ctx.strokeStyle=me?'#ffe8a0':'#b2f0ed';ctx.globalAlpha=.6+Math.sin(t*10)*.3;ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-2,25,0,Math.PI*2);ctx.stroke();ctx.globalAlpha=1;}
      if(c.shield){ctx.strokeStyle='#6affdf';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-3,27,0,Math.PI*2);ctx.stroke();}
      ctx.save();ctx.filter=CATALOG?.FILTER_SKIN(c.skin)||'none';
      HERO_V3.draw(ctx,{animal:species,skin:CATALOG?.BASE_SKIN(c.skin)||c.skin||'classic',facing,time:t,moving:intensity>.35,pose,reduced:reducedArt,quality:graphicsQuality});
      ctx.restore();
      PLAYER_ART?.front(ctx,{animal:species,accessory:c.accessory||'none',facing,time:t,pose,moving:intensity>.35,emotion:threatened?'danger':null,reduced:reducedArt,quality:graphicsQuality});
      if(me){ctx.fillStyle='#ffeb87';ctx.beginPath();ctx.moveTo(-9,-34);ctx.lineTo(-9,-42);ctx.lineTo(-3,-37);ctx.lineTo(2,-45);ctx.lineTo(7,-37);ctx.lineTo(9,-42);ctx.lineTo(9,-34);ctx.fill();}
      ctx.restore();
      if(c.alive&&!tiktokMode&&(me||world.time<8)){
        ctx.font='bold 10px system-ui';ctx.textAlign='center';const tw=ctx.measureText(c.name).width;
        const labelY=y+bounce+riderOffset-(species==='rabbit'?56:48);
        fillRound(x-tw/2-6,labelY-12,tw+12,16,6,me?'#244a46ee':'#21354bee');
        ctx.fillStyle=me?'#98ffcf':'#f5f7ff';ctx.fillText(c.name,x,labelY);
      }
      drawBotStamina(c,x,y);return;
    }
    if(SPRITES&&SPRITES.ready(species,c.skin||'classic')){
      ctx.save();ctx.translate(x+(winning?.dx||0),y+bounce+riderOffset+(winning?.dy||0));ctx.rotate(tilt+visual.tilt+(winning?.tilt||0));ctx.scale(scale*visual.scaleX*(winning?.scaleX||1),scale*visual.scaleY*(winning?.scaleY||1));ctx.scale(riderScale,riderScale);ctx.globalAlpha=alpha;
      if(protectedNow){ctx.strokeStyle=me?'#ffe8a0':'#b2f0ed';ctx.globalAlpha=.6+Math.sin(t*10)*.3;ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-2,24,0,Math.PI*2);ctx.stroke();ctx.globalAlpha=1;}
      if(c.shield){ctx.strokeStyle='#6affdf';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-3,25,0,Math.PI*2);ctx.stroke();}
      PLAYER_ART?.behind(ctx,species,t,pose,graphicsQuality,reducedArt);
      SPRITES.draw(ctx,species,c.skin||'classic',facing,spriteFrame,-29,-40,58);
      PLAYER_ART?.front(ctx,{animal:species,accessory:c.accessory||'none',facing,time:t,pose,moving: intensity>.35,emotion:threatened?'danger':null,reduced:reducedArt,quality:graphicsQuality});
      SIDE_ART?.draw(ctx,species,facing,t,intensity>.35,c.skin,reducedArt);
      if(me){ctx.fillStyle='#ffeb87';ctx.beginPath();ctx.moveTo(-9,-31);ctx.lineTo(-9,-41);ctx.lineTo(-3,-35);ctx.lineTo(2,-43);ctx.lineTo(7,-35);ctx.lineTo(9,-41);ctx.lineTo(9,-31);ctx.fill();}
      ctx.restore();
      if(c.alive&&!tiktokMode&&(me||world.time<8)){
        ctx.font='bold 10px system-ui';ctx.textAlign='center';const tw=ctx.measureText(c.name).width;
        const labelY=y+bounce+riderOffset-(species==='rabbit'?52:43);
        fillRound(x-tw/2-6,labelY-12,tw+12,16,6,me?'#244a46ee':'#21354bee');
        ctx.fillStyle=me?'#98ffcf':'#f5f7ff';ctx.fillText(c.name,x,labelY);
      }
      drawBotStamina(c,x,y);return;
    }
    ctx.save();ctx.translate(x+(winning?.dx||0),y+bounce+riderOffset+(winning?.dy||0));ctx.rotate(tilt+visual.tilt+(winning?.tilt||0));ctx.scale(scale*visual.scaleX*(winning?.scaleX||1),scale*visual.scaleY*(winning?.scaleY||1));ctx.scale(riderScale,riderScale);ctx.globalAlpha=alpha;
    if(protectedNow){ctx.strokeStyle=me?'#ffe8a0':'#b2f0ed';ctx.globalAlpha=.6+Math.sin(t*10)*.3;ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,0,23,0,Math.PI*2);ctx.stroke();ctx.globalAlpha=1;}
    if(c.shield){ctx.strokeStyle='#6affdf';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,-3,24,0,Math.PI*2);ctx.stroke();}
    ctx.fillStyle=coat;ctx.beginPath();ctx.ellipse(0,7,14,15,0,0,Math.PI*2);ctx.fill();
    if(species==='rabbit'){
      // Orelhas compridas com interior cor-de-rosa.
      fillRound(-15,-41,11,32,6,coat);fillRound(4,-41,11,32,6,coat);
      fillRound(-12,-37,5,23,3,'#ef9eaa');fillRound(7,-37,5,23,3,'#ef9eaa');
    }else if(species==='fox'||species==='cat'){
      ctx.fillStyle=coat;ctx.beginPath();ctx.moveTo(-18,-8);ctx.lineTo(-20,-30);ctx.lineTo(-2,-19);ctx.lineTo(2,-19);ctx.lineTo(20,-30);ctx.lineTo(18,-8);ctx.fill();
      ctx.fillStyle='#efafb3';ctx.beginPath();ctx.moveTo(-16,-16);ctx.lineTo(-17,-25);ctx.lineTo(-9,-19);ctx.moveTo(16,-16);ctx.lineTo(17,-25);ctx.lineTo(9,-19);ctx.fill();
      if(species==='fox'){
        ctx.fillStyle=coat;ctx.beginPath();ctx.ellipse(15,14,12,6,.6,0,Math.PI*2);ctx.fill();
      }
    }else{
      circle(-13,-13,9,coat);circle(13,-13,9,coat);circle(-13,-13,5,'#f49aa9');circle(13,-13,5,'#f49aa9');
    }
    circle(0,-5,17,coat);
    if(species==='fox'){
      ctx.fillStyle='#fff6ea';ctx.beginPath();ctx.moveTo(-15,-1);ctx.quadraticCurveTo(0,20,15,-1);ctx.quadraticCurveTo(0,8,-15,-1);ctx.fill();
    }else{circle(-9,0,8,'#fff0d8');circle(9,0,8,'#fff0d8');}
    circle(-7,-8,2.6,'#273345');circle(7,-8,2.6,'#273345');circle(-7.8,-9,1,'#ffffff');circle(6.3,-9,1,'#ffffff');
    circle(0,1,3,species==='fox'?'#303a43':'#9d6874');
    SIDE_ART?.draw(ctx,species,facing,t,intensity>.35,c.skin,reducedArt);
    ctx.strokeStyle='#8b6470';ctx.lineWidth=1.2;ctx.beginPath();ctx.moveTo(0,3);ctx.lineTo(-3,6);ctx.moveTo(0,3);ctx.lineTo(3,6);ctx.stroke();
    if(species==='cat'){
      ctx.strokeStyle='#f9eef1';ctx.lineWidth=1.1;ctx.beginPath();ctx.moveTo(-3,2);ctx.lineTo(-19,-1);ctx.moveTo(-3,5);ctx.lineTo(-19,8);ctx.moveTo(3,2);ctx.lineTo(19,-1);ctx.moveTo(3,5);ctx.lineTo(19,8);ctx.stroke();
    }
    circle(-13,3,3,'#ec8d8e66');circle(13,3,3,'#ec8d8e66');
    fillRound(-12,17,9,5,3,coat);fillRound(3,17,9,5,3,coat);
    if(me){
      ctx.fillStyle='#ffec8a';ctx.beginPath();ctx.moveTo(-7,species==='rabbit'?-41:-24);ctx.lineTo(-9,species==='rabbit'?-49:-34);ctx.lineTo(-1,species==='rabbit'?-43:-28);ctx.lineTo(5,species==='rabbit'?-50:-35);ctx.lineTo(8,species==='rabbit'?-41:-24);ctx.closePath();ctx.fill();
    }
    // Detalhes puramente estéticos, sem impacto no alcance ou velocidade.
    if(c.skin==='galaxy'){circle(11,10,2,'#f5f0ff');circle(-10,-21,1.8,'#f5f0ff');}
    if(c.skin==='gold'){circle(-10,-17,2,'#fff8be');circle(10,11,2,'#fff8be');}
    ctx.restore();
    if(c.alive&&!tiktokMode&&(me||world.time<8)){
      const label=c.name;
      ctx.font='bold 10px system-ui';ctx.textAlign='center';const tw=ctx.measureText(label).width;
      fillRound(x-tw/2-6,y+bounce-(species==='rabbit'?54:39),tw+12,16,6,me?'#244a46ee':'#21354bee');
      ctx.fillStyle=me?'#98ffcf':'#f5f7ff';ctx.fillText(label,x,y+bounce-(species==='rabbit'?42.5:27.5));
    }
    drawBotStamina(c,x,y);
  }
  function drawGimmicks(t){
    if(!world?.gimmicks?.length)return;
    const palette={spring:['#77ffab','✦'],wind:['#ffdd91','➜'],ice:['#a5edff','❄'],boost:['#b1a0ff','⚡']};
    ctx.save();
    for(const g of world.gimmicks){
      const [color,symbol]=palette[g.kind]||palette.spring;
      const cx=(g.x+.5)*T,cy=(g.y+.5)*T;
      ctx.fillStyle=color+'27';ctx.strokeStyle=color;ctx.lineWidth=2.2;
      ctx.beginPath();ctx.roundRect(g.x*T+7,g.y*T+7,T-14,T-14,9);ctx.fill();ctx.stroke();
      ctx.font='bold 21px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillStyle=color;
      const yy=economical()?0:Math.sin(t*3+g.x*.8)*2;ctx.fillText(symbol,cx,cy+yy);
    }
    ctx.restore();
  }
  function drawStormCrate(x,y,p){
    drawCrate(x,y,p,true);
    const a=x*T,b=y*T;
    ctx.strokeStyle='#cbe1e7';ctx.lineWidth=2;
    ctx.strokeRect(a+11,b+10,T-22,T-21);
    ctx.fillStyle='#eaf6ff';ctx.fillRect(a+21,b+13,6,5);
  }
  function drawStormCell(x,y,p,t){
    const kind=world.stormMode||'blocks';
    if(kind==='blocks'){drawStormCrate(x,y,p);return;}
    const a=x*T,b=y*T,cx=a+T/2,cy=b+T/2;
    if(kind==='lava'){
      // Frente de lava permanente: rocha escura + ondas de magma, econômico em dispositivos lentos.
      fillRound(a+1,b+1,T-2,T-2,7,'#361f2b');
      ctx.fillStyle='#c74025';ctx.fillRect(a+5,b+7,T-10,T-13);
      ctx.fillStyle='#fc8e36';ctx.beginPath();ctx.moveTo(a+6,b+18);
      for(let i=0;i<=4;i++){const xx=a+6+i*(T-12)/4,yy=b+16+(economical()?0:Math.sin(t*3.4+x*.7+i*.8)*3);ctx.lineTo(xx,yy);}
      ctx.lineTo(a+T-6,b+T-9);ctx.lineTo(a+6,b+T-9);ctx.fill();
      ctx.strokeStyle='#ffe078';ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(a+9,b+31);ctx.quadraticCurveTo(cx,b+21,a+T-10,b+32);ctx.stroke();
      return;
    }
    // Cratera de meteoro com fraturas incandescentes.
    fillRound(a+2,b+2,T-4,T-4,8,'#44323a');
    ctx.fillStyle='#201e2a';ctx.beginPath();ctx.ellipse(cx,cy,17,13,0,0,Math.PI*2);ctx.fill();
    ctx.strokeStyle='#e57139';ctx.lineWidth=2.6;ctx.beginPath();ctx.moveTo(cx-12,cy-2);ctx.lineTo(cx-2,cy+3);ctx.lineTo(cx+8,cy-7);ctx.moveTo(cx+2,cy+3);ctx.lineTo(cx+10,cy+10);ctx.stroke();
    circle(cx-5,cy-5,3,'#ffc26b');
  }
  function drawStorm(){
    const {x0,y0,x1,y1}=visibleTiles(),kind=world.stormMode||'blocks';
    // O próximo setor de fechamento fica tenuemente marcado, sem ser tratado como dano.
    if(world.stormRing>0&&world.time<1024){
      ctx.fillStyle=kind==='lava'?'#ff9a3840':kind==='meteors'?'#ffbd6530':'#ffda7630';
      for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++){
        if(world.tiles[y][x]!==5&&isStorm(x,y,world.stormRing)&&x>0&&y>0&&x<COLS-1&&y<ROWS-1)
          ctx.fillRect(x*T+5,y*T+5,T-10,T-10);
      }
    }
    for(const drop of world.stormDrops||[]){
      if(drop.x<x0||drop.x>x1||drop.y<y0||drop.y>y1||world.time<drop.at||world.time>=drop.land)continue;
      const progress=Math.min(1,Math.max(0,(world.time-drop.at)/Math.max(.01,drop.land-drop.at)));
      const cx=(drop.x+.5)*T,cy=(drop.y+.5)*T;
      if(kind==='lava'){
        ctx.save();ctx.globalAlpha=.35+.5*progress;
        ctx.fillStyle='#fe8239';ctx.fillRect(drop.x*T+3,drop.y*T+T*(1-progress),T-6,T*progress-3>0?T*progress-3:1);
        ctx.strokeStyle='#ffe29a';ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(drop.x*T+5,drop.y*T+T*(1-progress));ctx.lineTo(drop.x*T+T-5,drop.y*T+T*(1-progress));ctx.stroke();ctx.restore();
      }else if(kind==='meteors'){
        ctx.save();ctx.globalAlpha=.48+.5*progress;ctx.strokeStyle='#ffb45b';ctx.lineWidth=2.5+progress*2;
        ctx.beginPath();ctx.arc(cx,cy,18-progress*7,0,Math.PI*2);ctx.stroke();ctx.beginPath();ctx.moveTo(cx-5,cy);ctx.lineTo(cx+5,cy);ctx.moveTo(cx,cy-5);ctx.lineTo(cx,cy+5);ctx.stroke();
        const py=cy-(1-progress)*(1-progress)*T*4;
        ctx.strokeStyle='#ffac49';ctx.lineWidth=5;ctx.beginPath();ctx.moveTo(cx-12,py-21);ctx.lineTo(cx,py);ctx.stroke();
        ctx.fillStyle='#f6b55c';ctx.beginPath();ctx.arc(cx,py,7+progress*5,0,Math.PI*2);ctx.fill();
        ctx.fillStyle='#fff0b6';ctx.beginPath();ctx.arc(cx-2,py-3,3,0,Math.PI*2);ctx.fill();ctx.restore();
      }else{
        ctx.save();ctx.globalAlpha=.25+.35*progress;
        ctx.fillStyle='#fff3be';ctx.beginPath();ctx.ellipse(cx,(drop.y+.86)*T,13+progress*8,5+progress*4,0,0,Math.PI*2);ctx.fill();ctx.restore();
        ctx.save();ctx.translate(0,-(1-progress)*(1-progress)*T*4);
        drawStormCrate(drop.x,drop.y,PALETTES[mapName]);ctx.restore();
      }
    }
  }
  function drawChaosHazards(t){
    if(!world.chaosExtreme)return;
    const {x0,y0,x1,y1}=visibleTiles();
    ctx.save();
    for(const h of world.chaosHazards||[]){
      if(h.x<x0||h.x>x1||h.y<y0||h.y>y1||h.end<=world.time)continue;
      const active=world.time>=h.impact;
      const cx=(h.x+.5)*T,cy=(h.y+.5)*T;
      const shades={meteor:'#ffc16b',lava:'#ff754f',surge:'#83d9ff'};const color=shades[h.kind]||shades.meteor;
      ctx.globalAlpha=active?.58:.36;ctx.fillStyle=color;ctx.beginPath();ctx.roundRect(h.x*T+5,h.y*T+5,T-10,T-10,9);ctx.fill();
      ctx.globalAlpha=active?1:.65;ctx.lineWidth=active?3.8:2;ctx.strokeStyle=color;ctx.beginPath();ctx.arc(cx,cy,active?17:11+6*Math.sin(Math.max(0,(h.impact-world.time))*5),0,Math.PI*2);ctx.stroke();
      ctx.font='19px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillStyle='#fff7de';ctx.fillText(({meteor:'☄',lava:'🌋',surge:'⚡'})[h.kind]||'!',cx,cy);
    }ctx.restore();
  }
  function drawObjective(t){
    if(!world?.objectivesEnabled||!world.objective)return;
    const o=world.objective,{x0,y0,x1,y1}=visibleTiles();
    if(o.x<x0||o.x>x1||o.y<y0||o.y>y1)return;
    const x=(o.x+.5)*T,y=(o.y+.5)*T,completion=Math.min(1,(o.progress||0)/OBJECTIVES.HOLD_SECONDS);
    ctx.save();ctx.translate(x,y);
    ctx.globalAlpha=.30;ctx.fillStyle=o.contested?'#ff9571':'#67dcff';ctx.beginPath();ctx.arc(0,0,22+2*Math.sin(t*5),0,Math.PI*2);ctx.fill();
    ctx.globalAlpha=1;ctx.strokeStyle=o.contested?'#ff9171':'#abf1ff';ctx.lineWidth=3;ctx.beginPath();ctx.arc(0,0,20,0,Math.PI*2);ctx.stroke();
    ctx.lineWidth=5;ctx.strokeStyle='#fff3a9';ctx.beginPath();ctx.arc(0,0,25,-Math.PI/2,-Math.PI/2+Math.PI*2*completion);ctx.stroke();
    ctx.fillStyle='#e8ffff';ctx.font='bold 23px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';ctx.fillText('◆',0,-2);
    ctx.font='bold 10px system-ui';ctx.fillStyle=o.contested?'#ffc0a3':'#cefcff';ctx.fillText(o.contested?'DISPUTA':'NÚCLEO',0,-33);
    ctx.restore();
  }
  function drawParticles(){
    for(const p of world.particles){ctx.globalAlpha=Math.max(0,1-p.life/p.ttl);circle(p.x,p.y,p.r*(1-p.life/p.ttl/2),p.color);}ctx.globalAlpha=1;
  }
  function isFollowing(){return streamMode?cameraMode!=='full':cameraMode==='follow'||cameraMode==='auto'&&window.matchMedia('(max-width: 680px)').matches;}
  function updateViewButton(){viewButton.textContent=isFollowing()?'🗺️ Ver mapa inteiro':'🎯 Seguir jogador';}
  function updateCamera(dt){
    if(tiktokMode){
      let v=null;try{v=TTK()?.view?.({W,H,T,world,phase,camera});}catch(_){}
      const z=Math.max(1,Math.min(5,Number(v?.zoom)||1)),speed=Math.max(.5,Number(v?.speed)||3);
      if(!camera.initialized)camera.zoom=z;
      camera.zoom+=(z-camera.zoom)*Math.min(1,dt*speed);if(Math.abs(z-camera.zoom)<.002)camera.zoom=z;
      const cx=Number.isFinite(v?.x)?v.x:W/2,cy=Number.isFinite(v?.y)?v.y:H/2;
      const wx=Math.max(0,Math.min(W-W/camera.zoom,cx-W/camera.zoom/2)),wy=Math.max(0,Math.min(H-H/camera.zoom,cy-H/camera.zoom/2));
      if(!camera.initialized){camera.x=wx;camera.y=wy;camera.initialized=true;}
      else{const k=Math.min(1,dt*speed*1.4);camera.x+=(wx-camera.x)*k;camera.y+=(wy-camera.y)*k;}
      return;
    }
    const following=(phase==='spectating'||phase==='online-spectating'||isFollowing())&&(phase==='playing'||phase==='spectating'||phase==='online-playing'||phase==='online-spectating'||phase==='paused'||phase==='online-result'||streamMode&&phase==='stream-result');
    let wantedZoom=following?(streamMode?(window.innerWidth<=680?1.65:1.26):(window.innerWidth<=680?1.95:1.45)):1;
    // Na campanha dupla, a câmera acompanha os dois aliados ao mesmo tempo.
    // Diminui o zoom quando eles se afastam para ninguém sair da tela.
    const coopHeroes=storyMode&&storyPlayers===2&&!onlineMode?world.characters.slice(0,2).filter(c=>c.alive):[];
    if(coopHeroes.length===2){
      const dx=Math.abs(coopHeroes[0].visualX-coopHeroes[1].visualX)*T;
      const dy=Math.abs(coopHeroes[0].visualY-coopHeroes[1].visualY)*T;
      wantedZoom=Math.max(1,Math.min(wantedZoom,W/(dx+T*6),H/(dy+T*6)));
    }
    camera.zoom+=(wantedZoom-camera.zoom)*Math.min(1,dt*8);
    if(Math.abs(wantedZoom-camera.zoom)<.002)camera.zoom=wantedZoom;
    const active=streamMode?world.characters.find(c=>c.id===streamFocusId):onlineMode?world.characters.find(c=>c.netId===(phase==='online-spectating'?spectatorTargetId:onlinePlayerId)):(phase==='spectating'?world.characters.find(c=>c.id===spectatorTargetId):world.characters[0]);
    const subject=(active?.alive?active:null)||(!onlineMode&&storyMode&&storyPlayers===2&&world.characters[1]?.alive?world.characters[1]:null)||world.characters.find(c=>c.alive)||active;
    const centerX=coopHeroes.length===2?(coopHeroes[0].visualX+coopHeroes[1].visualX+1)*T/2:subject?(subject.visualX+.5)*T:W/2;
    const centerY=coopHeroes.length===2?(coopHeroes[0].visualY+coopHeroes[1].visualY+1)*T/2:subject?(subject.visualY+.5)*T:H/2;
    const wantedX=following?Math.max(0,Math.min(W-W/camera.zoom,centerX-W/camera.zoom/2)):0;
    const wantedY=following?Math.max(0,Math.min(H-H/camera.zoom,centerY-H/camera.zoom/2)):0;
    if(!camera.initialized){camera.x=wantedX;camera.y=wantedY;camera.initialized=true;}
    else {camera.x+=(wantedX-camera.x)*Math.min(1,dt*10);camera.y+=(wantedY-camera.y)*Math.min(1,dt*10);}
  }
  function render(t){
    if(!world)return;
    const p=storyMode?(STORY_PALETTES[STORY.regionFor(storyStage).id]||PALETTES[mapName]):PALETTES[mapName];ctx.clearRect(0,0,W,H);ctx.save();
    ctx.translate(-camera.x*camera.zoom,-camera.y*camera.zoom);ctx.scale(camera.zoom,camera.zoom);
    if(phase==='playing'&&shake>.3)ctx.translate(rand(-shake,shake),rand(-shake,shake));
    drawGround(p);
    drawAmbience(t);
    const {x0,y0,x1,y1}=visibleTiles();
    for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++){
      if(world.tiles[y][x]===1){if(!(storyMode&&world.storyScenery?.has(key(x,y))))drawWall(x,y,p);}
      else if(world.tiles[y][x]===2)drawCrate(x,y,p);
      else if(world.tiles[y][x]===3)drawCrate(x,y,p,true);
      else if(world.tiles[y][x]===4)drawCrystal(x,y);
      else if(world.tiles[y][x]===5)drawStormCell(x,y,p,t);
    }
    drawCrateDebris();
    drawGimmicks(t);
    drawPortals(t);
    // Alertas vermelhos no piso removidos: a chama real mostra a área atingida.
    for(const [xy,type] of world.items){const [x,y]=xy.split(',').map(Number);if(x>=x0-1&&x<=x1+1&&y>=y0-1&&y<=y1+1)drawItem(x,y,type,t);}
    for(const b of world.bombs)if(b.x>=x0-2&&b.x<=x1+2&&b.y>=y0-2&&b.y<=y1+2)drawBomb(b,t);
    const flameCells=new Set(world.flames.map(f=>key(f.x,f.y)));
    for(const f of world.flames)if(f.x>=x0-2&&f.x<=x1+2&&f.y>=y0-2&&f.y<=y1+2)drawFlame(f,t,flameCells);
    drawStorm();
    drawChaosHazards(t);
    drawObjective(t);
    FX.world(ctx,T,'under');
    for(const c of world.characters){
      const ax=c.visualX??c.x,ay=c.visualY??c.y;
      if(ax<x0-3||ax>x1+3||ay<y0-3||ay>y1+3)continue;
      drawAnimal(c,t);
      if(c.boss&&c.alive){
        const cx=(c.visualX+.5)*T,cy=(c.visualY+.5)*T-42;
        ctx.font='18px system-ui';ctx.textAlign='center';ctx.fillText('👑',cx,cy-7);
        fillRound(cx-22,cy+1,44,6,3,'#381d39');fillRound(cx-21,cy+2,42*Math.max(0,c.hp)/c.maxHp,4,2,'#f2ac6b');
      }
    }
    if(!economical())drawParticles();
    FX.world(ctx,T,'over');
    ctx.restore();
    drawLocalCues(t);
    if(tiktokMode){try{TTK()?.draw?.(ctx,{t,W,H,T,camera,world,phase,toScreen:(x,y)=>[((x+.5)*T-camera.x)*camera.zoom,((y+.5)*T-camera.y)*camera.zoom]});}catch(e){console.error(e);}}
  }
  function drawLocalCues(t){
    if(streamMode)return;
    const me=onlineMode?world.characters.find(c=>c.netId===onlinePlayerId):world.characters[0];
    if(!me||!me.alive||!['playing','online-playing'].includes(phase))return;
    const x=((me.visualX??me.x)+.5)*T*camera.zoom-camera.x*camera.zoom;
    const y=((me.visualY??me.y)+.5)*T*camera.zoom-camera.y*camera.zoom;
    if(!Number.isFinite(x+y))return;
    if(t<startArrowUntil){
      const remaining=startArrowUntil-t;
      ctx.save();ctx.translate(x,y);
      const above=y>120,dir=above?1:-1;
      ctx.scale(1,dir);
      ctx.translate(0,-32);
      const wobble=matchMedia('(prefers-reduced-motion: reduce)').matches?0:Math.sin(t*5)*3;
      ctx.translate(0,wobble);
      ctx.globalAlpha=Math.min(1,remaining*1.5);
      // Weathered wooden arrow, its tip always points to this player's avatar.
      ctx.fillStyle='#67432a';ctx.strokeStyle='#e5b979';ctx.lineWidth=3;
      ctx.beginPath();ctx.moveTo(-17,-73);ctx.lineTo(17,-73);ctx.lineTo(17,-29);ctx.lineTo(31,-29);ctx.lineTo(0,-2);ctx.lineTo(-31,-29);ctx.lineTo(-17,-29);ctx.closePath();ctx.fill();ctx.stroke();
      ctx.strokeStyle='#ad7b4a';ctx.lineWidth=2;
      for(let i=0;i<4;i++){ctx.beginPath();ctx.moveTo(-13,-67+i*9);ctx.lineTo(12,-63+i*9);ctx.stroke();}
      ctx.fillStyle='#dbc298';for(const a of [[-11,-62],[10,-42]]){ctx.beginPath();ctx.arc(...a,2,0,Math.PI*2);ctx.fill();}
      ctx.restore();
      ctx.save();ctx.globalAlpha=Math.min(1,remaining*1.5);
      const labelY=above?y-118:y+106;
      ctx.fillStyle='#442e20ee';ctx.strokeStyle='#d7a873';ctx.lineWidth=2;
      ctx.beginPath();ctx.roundRect(x-32,labelY-12,64,23,5);ctx.fill();ctx.stroke();
      ctx.fillStyle='#ffe3a7';ctx.textAlign='center';ctx.textBaseline='middle';ctx.font='900 14px system-ui';ctx.fillText('VOCÊ',x,labelY);ctx.restore();
    }
    if(arrivalHalo&&t<arrivalHalo.until){
      const hx=((arrivalHalo.x+.5)*T-camera.x)*camera.zoom;
      const hy=((arrivalHalo.y+.5)*T-camera.y)*camera.zoom;
      const age=t-arrivalHalo.started,fade=Math.min(1,(arrivalHalo.until-t)*1.5);
      ctx.save();ctx.globalAlpha=Math.max(0,fade);ctx.translate(hx,hy);
      ctx.strokeStyle='#9cfff0';ctx.lineWidth=4;
      for(let i=0;i<2;i++){
        const radius=30+age*12+i*13;
        ctx.beginPath();ctx.ellipse(0,0,radius,radius*.55,0,0,Math.PI*2);ctx.stroke();
      }
      ctx.fillStyle='#f7fcff';ctx.textAlign='center';ctx.font='800 12px system-ui';ctx.fillText('SAÍDA DO PORTAL',0,-49);ctx.restore();
    }
  }
  let lastMusicCaption='';
  function loop(now){
    const activeBattle=['playing','spectating','paused','online-playing','online-spectating'].includes(phase);
    const bossBattle=activeBattle&&storyMode&&Boolean(world?.characters?.some(c=>c.boss&&c.alive));
    const musicMode=activeBattle?(bossBattle?'boss':'battle'):'menu';
    MUSIC?.setMode(musicMode);
    const caption={menu:'VYRON Adventure · Menu',battle:'VYRON Bomb Rush · Batalha',boss:'VYRON Final Showdown · Chefão'}[musicMode];
    if(caption!==lastMusicCaption){lastMusicCaption=caption;const label=$('musicNowPlaying');if(label)label.textContent=caption;}
    MUSIC?.setDucked(phase==='paused');
    const active=['playing','spectating','online-playing','online-spectating'].includes(phase);
    PERF?.sample(now,active&&!document.hidden);
    const dt=Math.max(0,Math.min(.04,(now-lastFrame)/1000||0));lastFrame=now;
    if(!streamPaused&&(phase==='playing'||phase==='spectating'))tick(dt);
    if(streamMode)streamMaintenance();
    if(phase==='online-playing'&&queuedTurn&&nowSeconds()<queuedTurnUntil)syncOnlineMovement();
    // O servidor decide colisões; o cliente interpola somente o relógio visual entre snapshots,
    // mantendo a animação da queda das caixas suave também nas partidas online.
    if(onlineMode&&world&&(phase==='online-playing'||phase==='online-spectating')){
      world.time+=dt;world.remaining=Math.max(0,world.remaining-dt);
    }
    if(world&&phase!=='paused'&&!streamPaused)FX.update(dt);
    if(phase==='online-playing')syncOnlineMovement();
    if(onlineMode&&world){for(const c of world.characters){
      const own=c.netId===onlinePlayerId;
      const delta=Math.abs(c.x-c.visualX)+Math.abs(c.y-c.visualY);
      const unsafe=world.flames.some(f=>f.x===c.x&&f.y===c.y)||!c.alive;
      const blend=unsafe||delta>2.1?1:Math.min(1,dt*(own?25:19));
      c.visualX+=(c.x-c.visualX)*blend;c.visualY+=(c.y-c.visualY)*blend;
    }}
    if(world)for(const b of world.bombs){b.visualX=(b.visualX??b.x)+(b.x-(b.visualX??b.x))*Math.min(1,dt*19);b.visualY=(b.visualY??b.y)+(b.y-(b.visualY??b.y))*Math.min(1,dt*19);}
    if(world)updateCamera(dt);
    if(world)updateDanger(now/1000);
    document.body.classList.toggle('arena-running',['playing','spectating','paused','online-playing','online-spectating'].includes(phase));
    document.body.classList.toggle('arena-focus',focusArena&&['playing','spectating','paused','online-playing','online-spectating'].includes(phase));
    if(ui.toast.classList.contains('visible')&&now/1000>currentToastUntil)ui.toast.classList.remove('visible');
    if(deathCardUntil&&now/1000>=deathCardUntil)hideDeathCard();
    // Independent render governor: physics/server updates still happen on every tick.
    if(!document.hidden&&now-lastRenderTime>=Math.max(tiktokMode?32:15,PERF?.interval()||((economical())?33:16))){render(now/1000);lastRenderTime=now;}
    const stat=$('fpsMeter');if(stat&&Math.floor(now/900)!==Math.floor((now-dt*1000)/900)){const perf=PERF?.status();stat.textContent=`${perf?.fps||60} FPS`;stat.title=`Render alvo: ${perf?.target||60} FPS`;}
    updateAbilityReadout();
    requestAnimationFrame(loop);
  }
  // Trilhas MP3 originais em loop, carregadas somente quando necessárias.
  // Sintetizador anterior fica como reserva se o navegador não oferecer Audio.
  function refreshAudioControls(){
    ui.sound.textContent=soundEnabled?'♫':'♪';
    ui.sound.title=soundEnabled?'Silenciar jogo':'Ativar áudio';ui.sound.setAttribute('aria-label',ui.sound.title);
    $('musicVolume').value=String(Math.round(musicVolume*100));$('sfxVolume').value=String(Math.round(sfxVolume*100));
    $('musicVolumeLabel').textContent=Math.round(musicVolume*100)+'%';$('sfxVolumeLabel').textContent=Math.round(sfxVolume*100)+'%';
    if(musicGain&&audio)musicGain.gain.setTargetAtTime(!MUSIC&&soundEnabled?musicVolume*.085:0,audio.currentTime,.04);
    MUSIC?.setEnabled(soundEnabled);
    MUSIC?.setVolume(musicVolume);
  }
  function initAudio(){
    if(!soundEnabled)return;
    MUSIC?.unlock();
    try{
      if(!audio&&tiktokMode){const bridge=ttAudioBridge();if(bridge){audio=bridge.ctx;ttBridgeOut=bridge.input;}}
      audio??=new (window.AudioContext||window.webkitAudioContext)();
      if(audio.state==='suspended')audio.resume().catch(()=>{});
      if(!musicGain){musicGain=audio.createGain();musicGain.connect(ttBridgeOut||audio.destination);}
      refreshAudioControls();
      if(!MUSIC&&!musicTimer){nextMusicNote=audio.currentTime+.04;musicTimer=setInterval(scheduleMusic,120);}
    }catch(_){}
  }
  const MELODY=[392,440,523.25,440,349.23,392,493.88,392,329.63,392,440,329.63,293.66,329.63,392,293.66];
  const BASS=[130.81,130.81,146.83,146.83,110,110,123.47,123.47];
  function scheduleMusic(){
    if(!audio||audio.state!=='running'||!musicGain)return;
    if(document.hidden){nextMusicNote=audio.currentTime+.10;return;}
    if(nextMusicNote<audio.currentTime-.5)nextMusicNote=audio.currentTime+.05;
    let count=0;
    while(nextMusicNote<audio.currentTime+.28&&count++<5){
      const n=musicNoteIndex++,at=nextMusicNote;nextMusicNote+=.285;
      if(musicVolume<=0||!soundEnabled)continue;
      function note(freq,dur,level,wave){
        const osc=audio.createOscillator(),gain=audio.createGain();osc.type=wave;
        osc.frequency.setValueAtTime(freq,at);gain.gain.setValueAtTime(.0001,at);
        gain.gain.linearRampToValueAtTime(level,at+.015);gain.gain.exponentialRampToValueAtTime(.0001,at+dur);
        osc.connect(gain);gain.connect(musicGain);osc.start(at);osc.stop(at+dur+.02);
      }
      note(MELODY[n%MELODY.length],.23,.14,'triangle');
      if(n%4===0)note(BASS[Math.floor(n/4)%BASS.length],.65,.24,'sine');
    }
  }
  function playSfx(type){
    if(!soundEnabled||sfxVolume<=0||!audio||audio.state!=='running')return;
    const now=audio.currentTime;
    if(now-(lastSoundAt[type]??-100)<(['meteor','lava','stormCrate'].includes(type)?.30:type==='boom'?.08:.045))return;
    lastSoundAt[type]=now;
    function tone(freq,end,duration,wave='sine',volume=.023,delay=0){
      const at=now+delay,o=audio.createOscillator(),g=audio.createGain();
      o.type=wave;o.frequency.setValueAtTime(Math.max(40,freq),at);
      o.frequency.exponentialRampToValueAtTime(Math.max(40,end),at+duration);
      g.gain.setValueAtTime(.0001,at);
      g.gain.exponentialRampToValueAtTime(Math.max(.0001,volume*sfxVolume),at+.012);
      g.gain.exponentialRampToValueAtTime(.0001,at+duration);
      o.connect(g);g.connect(ttBridgeOut||audio.destination);o.start(at);o.stop(at+duration+.025);
    }
    try{
      if(type==='start'){tone(440,560,.12,'triangle');tone(660,880,.16,'sine',.022,.11);}
      else if(type==='drop'){tone(285,90,.16,'triangle',.052);tone(185,72,.08,'sine',.032,.05);}
      else if(type==='boom'){tone(190,43,.42,'sawtooth',.076);tone(88,38,.52,'triangle',.068);tone(310,80,.14,'square',.016);}
      else if(type==='power'){tone(590,850,.11,'sine',.028);tone(800,1200,.16,'triangle',.026,.09);}
      else if(type==='win'){for(const [i,n] of [523,659,784,1047].entries())tone(n,n*1.02,.20,'triangle',.03,i*.1);}
      else if(type==='lose'){tone(480,280,.2,'triangle',.029);tone(300,150,.24,'sine',.028,.14);}
      else if(type==='warning'){tone(540,410,.10,'square',.020);tone(540,410,.10,'square',.020,.17);}
      else if(type==='shield'){tone(370,900,.27,'sine',.024);tone(620,1180,.23,'triangle',.021,.05);}
      else if(type==='crate'||type==='stormCrate'){tone(420,160,.11,'triangle',.025);tone(190,80,.13,'square',.009,.04);}
      else if(type==='meteor'){tone(540,78,.36,'sawtooth',.041);tone(120,42,.42,'triangle',.048,.04);tone(920,230,.16,'triangle',.016);}
      else if(type==='lava'){tone(140,62,.52,'sawtooth',.030);tone(95,53,.62,'triangle',.045,.06);}
      else if(type==='dash'){tone(400,950,.17,'sawtooth',.018);}
      else if(type==='remote'){tone(950,390,.16,'square',.018);}
      else if(type==='portal'){tone(320,820,.31,'sine',.025);tone(750,480,.23,'triangle',.013,.08);}
    }catch(_){}
  }
  function cycleBombStyle(playerId=0){
    if(!world||!['playing','spectating','online-playing'].includes(phase))return;
    if(onlineMode){if(playerId===0)window.BoomArenaNetwork?.cycleBombStyle();return;}
    if(playerId===1&&(!storyMode||storyPlayers!==2))return;
    const player=world.characters[playerId];if(!player.alive)return;
    const type=BOMBS.next(player);message('💣 Bomba selecionada: '+BOMBS.TYPES[type].name,1.6);
  }
  function bindControls(){
    window.addEventListener('keydown',(e)=>{
      if(e.target instanceof Element&&e.target.closest('input,textarea,select,[contenteditable=true]'))return;
      if(e.code in KEY_DIR){
        e.preventDefault();const d=KEY_DIR[e.code];
        if(storyMode&&storyPlayers===2&&e.code.startsWith('Arrow')){held2=held2.filter(v=>v!==d);held2.push(d);}
        else {held=held.filter(v=>v!==d);held.push(d);rememberTurn(d);syncOnlineMovement();}
      }
      else if(e.code==='KeyB'&&!e.repeat){e.preventDefault();cycleBombStyle();}
      else if(e.code==='Space'){e.preventDefault();if(!e.repeat&&phase==='online-playing'){initAudio();window.BoomArenaNetwork?.placeBomb();playSfx('drop');}else if(!e.repeat&&phase==='playing'){initAudio();placeBomb(world.characters[0]);}else if(!e.repeat&&phase==='menu')runAction();}
      else if(['ShiftLeft','ShiftRight','KeyR'].includes(e.code)){e.preventDefault();if(!e.repeat)handleAbility(e.code==='KeyR'?'remote':'dash');}
      else if(e.code==='Escape'||e.code==='KeyP'){e.preventDefault();if(phase==='playing')pause();else if(phase==='paused')resume();}
      else if(storyMode&&storyPlayers===2&&!e.repeat&&['KeyI','KeyO','KeyU'].includes(e.code)&&phase==='playing'){
        e.preventDefault();initAudio();if(e.code==='KeyU')cycleBombStyle(1);else handleAbility(e.code==='KeyO'?'remote':'dash',1);
      }
      else if(e.code==='Enter'&&!e.repeat&&phase==='playing'&&storyMode&&storyPlayers===2){e.preventDefault();initAudio();placeBomb(world.characters[1]);}
      else if(e.code==='Enter'&&!e.repeat&&phase!=='playing')runAction();
    },{passive:false});
    window.addEventListener('keyup',(e)=>{if(e.code in KEY_DIR){const d=KEY_DIR[e.code];if(storyMode&&storyPlayers===2&&e.code.startsWith('Arrow'))held2=held2.filter(v=>v!==d);else {held=held.filter(v=>v!==d);syncOnlineMovement();}}});
    window.addEventListener('blur',()=>{held=[];held2=[];touchDir=null;touchDir2=null;queuedTurn=null;if(phase==='playing')pause();else if(phase==='online-playing')window.BoomArenaNetwork?.setDirection(null,null);});
    document.addEventListener('visibilitychange',()=>{lastFrame=performance.now();PERF?.reset();MUSIC?.setHidden(document.hidden);if(document.hidden&&phase==='playing')pause();else if(document.hidden&&phase==='online-playing')window.BoomArenaNetwork?.setDirection(null);});
    $('modeStoryBtn')?.addEventListener('click',()=>{
      $('modeSoloBtn').click();
      $('modeSoloBtn').classList.remove('active');$('modeSoloBtn').setAttribute('aria-pressed','false');
      $('modeStoryBtn').classList.add('active');$('modeStoryBtn').setAttribute('aria-pressed','true');
      document.body.classList.add('story-selecting');
      if(!onlineMode&&phase!=='playing')showMenu();
      renderStoryList();
    });
    for(const name of ['modeSoloBtn','modeOnlineBtn'])$(name)?.addEventListener('click',()=>{
      document.body.classList.remove('story-selecting');
      $('modeStoryBtn').classList.remove('active');$('modeStoryBtn').setAttribute('aria-pressed','false');
    });
    $('storyChapter').addEventListener('change',renderStoryList);
    $('storyPlayers').addEventListener('change',renderStoryList);
    $('storyContinueBtn').addEventListener('click',()=>{initAudio();continueStoryWithCoins();});
    $('startStoryBtn').addEventListener('click',()=>{initAudio();startStory(Number($('storyChapter').value));});
    $('createOnlineStoryBtn').addEventListener('click',()=>window.BoomArenaNetwork?.createOnlineStory(Number($('storyChapter').value)));
    $('joinOnlineStoryBtn').addEventListener('click',()=>window.BoomArenaNetwork?.joinOnlineStory($('storyOnlineCode').value));
    $('storyOnlineCode').addEventListener('input',()=>{$('storyOnlineCode').value=$('storyOnlineCode').value.toUpperCase().replace(/[^0-9A-F]/g,'').slice(0,6);});
    $('difficultyChoices').querySelectorAll('button').forEach(btn=>btn.addEventListener('click',()=>{
      difficulty=btn.dataset.difficulty;$('difficultyChoices').querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===btn));if(phase==='menu')preview();
    }));
    $('soloGameModes').querySelectorAll('button').forEach(btn=>btn.addEventListener('click',()=>{
      soloMode=btn.dataset.mode;matchMode=soloMode;
      $('soloGameModes').querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===btn));
      if(phase==='menu')preview();
    }));
    const chaosToggle=$('soloExtreme');if(chaosToggle){chaosToggle.checked=soloExtreme;chaosToggle.addEventListener('change',()=>{soloExtreme=chaosToggle.checked;if(phase==='menu')preview();});}
    const remixInput=$('soloRemix');remixInput.checked=remixEnabled;
    remixInput.addEventListener('change',()=>{remixEnabled=remixInput.checked;try{localStorage.setItem('vyron-boom-remix',remixEnabled?'on':'off');}catch(_){}message(remixEnabled?'🎲 Próximas rodadas: mapas surpresa!':'🗺 Mapas surpresa desligados.');});
    $('mapChoices').querySelectorAll('button').forEach(btn=>btn.addEventListener('click',()=>{
      mapName=btn.dataset.map;$('mapChoices').querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===btn));
      if(mapName==='chaos'){ensureChaosPreset(true);soloExtreme=true;if(chaosToggle)chaosToggle.checked=true;}
      if(phase==='menu')preview();
    }));
    const sizeSelect=$('soloSize'),layoutSelect=$('soloLayout');
    sizeSelect.value=arenaSize;layoutSelect.value=arenaLayout;
    sizeSelect.addEventListener('change',()=>{customMap=null;setArenaDimensions(sizeSelect.value);if(phase==='menu')preview();});
    layoutSelect.addEventListener('change',()=>{arenaLayout=RULES.normalizeLayout(layoutSelect.value);customMap=null;if(phase==='menu')preview();});
    document.addEventListener('boom:custom-map',e=>{const result=RULES.validateCustom(e.detail?.tiles,e.detail?.size);
      if(!result.ok){message('Mapa personalizado inválido: '+result.error,3);return;}
      customMap={size:result.size,tiles:result.tiles};setArenaDimensions(result.size);sizeSelect.value=result.size;
      if(phase==='menu')preview();message('🛠 Mapa personalizado aplicado!');
    });
    const assistSelect=$('turnAssist');
    assistSelect.checked=assistTurns;
    assistSelect.addEventListener('change',()=>{assistTurns=assistSelect.checked;try{localStorage.setItem('vyron-boom-assist-turns',assistTurns?'on':'off');}catch(_){}syncOnlineMovement();message(assistTurns?'🎯 Ajuda de curvas ligada':'🎯 Ajuda de curvas desligada');});
    const graphicsSelect=$('graphicsQuality');
    graphicsSelect.value=graphicsQuality;
    graphicsSelect.addEventListener('change',()=>{
      graphicsQuality=graphicsSelect.value;FX.setQuality(graphicsQuality);PERF?.configure(graphicsQuality,economical());configureCanvas();
      try{localStorage.setItem('vyron-boom-graphics',graphicsQuality);}catch(_){}
      message('🎨 Gráficos: '+graphicsSelect.selectedOptions[0].textContent.trim());
    });
    ui.action.addEventListener('click',runAction);
    $('pauseBtn').addEventListener('click',()=>{if(phase==='playing')pause();else if(phase==='paused')resume();});
    $('storyExitBtn').addEventListener('click',()=>{if(storyMode&&onlineMode){window.BoomArenaNetwork?.leave();}else if(storyMode){storyMode=false;returnSolo();}});
    $('restartBtn').addEventListener('click',()=>{if(onlineMode){window.BoomArenaNetwork?.leave();return;}initAudio();if(storyMode)startStory(storyStage);else startMatch();});
    refreshAudioControls();
    ui.sound.addEventListener('click',()=>{soundEnabled=!soundEnabled;try{localStorage.setItem('vyron-boom-sound',soundEnabled?'on':'off');}catch(_){}refreshAudioControls();initAudio();if(soundEnabled)playSfx('power');});
    for(const [id,field] of [['musicVolume','music'],['sfxVolume','sfx']])$(id).addEventListener('input',e=>{
      const v=Math.max(0,Math.min(1,Number(e.target.value)/100));
      if(field==='music')musicVolume=v;else sfxVolume=v;
      try{localStorage.setItem(`vyron-boom-${field}-volume`,String(v));}catch(_){}
      refreshAudioControls();initAudio();
    });
    document.addEventListener('pointerdown',()=>initAudio(),{passive:true});
    document.addEventListener('keydown',()=>initAudio(),{passive:true});
    viewButton.addEventListener('click',()=>{cameraMode=isFollowing()?'full':'follow';camera.initialized=false;updateViewButton();});
    const focusBtn=$('focusModeBtn');
    function setFocus(enabled){
      focusArena=Boolean(enabled);
      if(focusArena&&['playing','paused','spectating','online-playing','online-spectating'].includes(phase))window.scrollTo({top:0,behavior:'instant'});focusBtn.setAttribute('aria-pressed',String(focusArena));
      focusBtn.innerHTML=focusArena?'↙ <span>Sair do modo arena</span>':'⛶ <span>Modo arena</span>';
      document.body.classList.toggle('arena-focus',focusArena);
      // Camera and canvas are recalculated after the layout settles.
      requestAnimationFrame(()=>{camera.initialized=false;configureCanvas();});
      try{localStorage.setItem('vyron-boom-focus',focusArena?'on':'off');}catch(_){}
    }
    focusBtn.addEventListener('click',()=>setFocus(!focusArena));
    if(focusPreference)setFocus(true);
    window.addEventListener('resize',()=>{if(cameraMode==='auto')updateViewButton();camera.initialized=false;PERF?.configure(graphicsQuality,economical());configureCanvas();});
    $('fullscreenBtn').addEventListener('click',async()=>{try{if(!document.fullscreenElement)await document.documentElement.requestFullscreen();else await document.exitFullscreen();}catch(_){message('Tela cheia indisponível neste navegador');}});
    const pressButtons=$('touchPanel').querySelectorAll('[data-dir]');
    for(const btn of pressButtons){
      const down=(e)=>{e.preventDefault();if(phase!=='playing'&&phase!=='online-playing')return;touchDir=btn.dataset.dir;rememberTurn(touchDir);btn.classList.add('pressed');syncOnlineMovement();try{btn.setPointerCapture(e.pointerId);}catch(_){}};
      const up=(e)=>{e.preventDefault();if(touchDir===btn.dataset.dir)touchDir=null;btn.classList.remove('pressed');syncOnlineMovement();};
      btn.addEventListener('pointerdown',down);btn.addEventListener('pointerup',up);btn.addEventListener('pointercancel',up);btn.addEventListener('lostpointercapture',up);
    }
    $('touchBombStyle').addEventListener('pointerdown',e=>{e.preventDefault();cycleBombStyle();});
    for(const [id,action] of [['touchDash','dash'],['touchRemote','remote']]){
      $(id).addEventListener('pointerdown',e=>{e.preventDefault();handleAbility(action);});
    }
    for(const btn of $('storyCoopTouch').querySelectorAll('[data-coop-dir]')){
      const down=e=>{e.preventDefault();if(phase!=='playing'||!storyMode||storyPlayers!==2)return;touchDir2=btn.dataset.coopDir;btn.classList.add('pressed');try{btn.setPointerCapture(e.pointerId);}catch(_){}};
      const up=e=>{e.preventDefault();if(touchDir2===btn.dataset.coopDir)touchDir2=null;btn.classList.remove('pressed');};
      btn.addEventListener('pointerdown',down);for(const ev of ['pointerup','pointercancel','lostpointercapture'])btn.addEventListener(ev,up);
    }
    $('storyCoopBomb').addEventListener('pointerdown',e=>{e.preventDefault();if(storyMode&&storyPlayers===2&&phase==='playing'){initAudio();placeBomb(world.characters[1]);}});
    for(const [id,action] of [['storyCoopDash','dash'],['storyCoopRemote','remote']])
      $(id).addEventListener('pointerdown',e=>{e.preventDefault();if(storyMode&&storyPlayers===2){initAudio();handleAbility(action,1);}});
    $('storyCoopStyle').addEventListener('pointerdown',e=>{e.preventDefault();cycleBombStyle(1);});
    $('touchBomb').addEventListener('pointerdown',e=>{e.preventDefault();if(phase==='playing'){initAudio();placeBomb(world.characters[0]);}else if(phase==='online-playing'){initAudio();window.BoomArenaNetwork?.placeBomb();playSfx('drop');}e.currentTarget.classList.add('pressed');});
    for(const event of ['pointerup','pointercancel','pointerleave'])$('touchBomb').addEventListener(event,e=>e.currentTarget.classList.remove('pressed'));
    document.addEventListener('contextmenu',e=>{if(e.target.closest('.touch-panel'))e.preventDefault();});
  }
  let lastAbilityText='';
  function updateAbilityReadout(){
    const me=onlineMode?world?.characters.find(c=>c.netId===onlinePlayerId):world?.characters?.[0];
    const ready=me?.alive&&(phase==='playing'||phase==='online-playing');
    const remain=me?.dash?Math.max(0,ABILITIES.DASH_COOLDOWN-(world.time-(me.dashLast??-100))):0;
    const dash=me?.dash?(remain>0.04?`recarga ${remain.toFixed(1)}s`:'pronto'):'bloqueado';
    const remote=me?.remote?(ABILITIES.oldestRemoteBomb(world.bombs,onlineMode?me.netId:me.id)?'pronto':'aguardando bomba'):'bloqueado';
    const mountSprint=MOUNT_ART?.canSprint(me,world.time,storyMode&&!onlineMode);
    const mountedStory=storyMode&&!onlineMode&&me?.mount&&me.mount!=='none';
    const mountRemaining=mountedStory?MOUNT_ART.sprintRemaining(me,world.time):0;
    const isMisfire=BOMBS.normalize(me?.bombStyle)==='spark';
    const text=`💣 ${BOMBS.TYPES[BOMBS.normalize(me?.bombStyle)].name} · ⏱ ${isMisfire?'aleatório: 0,65–5,0s':BOMBS.FUSE_SECONDS.toFixed(1)+'s'} · ❄ Gelo: 2s (3 casas) · 💨 Impulso: ${dash} · 🐉 Corrida: ${mountedStory?(mountSprint?'pronta':mountRemaining.toFixed(1)+'s'):'campanha com montaria'} · ⚡ Detonador: ${remote}`;
    $('bombStyleShort').textContent=BOMBS.TYPES[BOMBS.normalize(me?.bombStyle)].name.toUpperCase().slice(0,7);
    if(text!==lastAbilityText){$('abilityReadout').textContent=text;lastAbilityText=text;}
    const stats=MOTION.powers(me);
    const curse=(STORY.activeCurses?.(me,world.time)||[]).map(id=>STORY.CURSES?.[id]?.name).filter(Boolean).join(', ');
    const textStats=`🔥 ${stats.range} casas · 💣 ${STORY.bombLimit?STORY.bombLimit(me,world.time):stats.bombs} · ⚡ ${stats.speed} · 🛡 ${stats.shields}${stats.abilities.length?' · ✨ '+stats.abilities.join(', '):''}${curse?' · ☠ '+curse:''}`;
    if(textStats!==lastStatsText){$('playerLiveStats').textContent=textStats;lastStatsText=textStats;}
    $('touchDash').disabled=!(ready&&(ABILITIES.canDash(me,world.time)||mountSprint));
    $('touchRemote').disabled=!(ready&&me?.remote&&ABILITIES.oldestRemoteBomb(world.bombs,onlineMode?me.netId:me.id));
    $('touchBombStyle').disabled=!(ready&&(me?.bombStyles||[]).length>1);
  }
  function configureCanvas(){
    const screenWidth=canvas.getBoundingClientRect().width||W;
    const scale=(screenWidth/W)*Math.min(window.devicePixelRatio||1,economical()?1.4:graphicsQuality==='high'?2.2:1.8);
    // Nunca ultrapassar o tamanho lógico em telas menores; desenho continua em coordenadas W×H.
    const dpr=Math.max(.18,Math.min(scale,economical()?1:graphicsQuality==='high'?2:1.5));
    canvas.width=Math.round(W*dpr);canvas.height=Math.round(H*dpr);
    ctx.setTransform(dpr,0,0,dpr,0,0);
  }

  function onlineLobby(){
    startArrowUntil=0;arrivalHalo=null;resetDeathReport();
    $('teamScoreboard').hidden=true;$('spectatorBar').hidden=true;document.body.classList.remove('is-spectating');spectatorTargetId=null;
    if(!onlineMode)return;
    phase='online-lobby';held=[];touchDir=null;ui.toast.classList.remove('visible');
    world=makeWorld();camera.initialized=false;updateHud();
    ui.action.style.display='none';ui.pause.disabled=true;ui.pause.textContent='Ⅱ Sem pausa';
    $('playerDot').textContent='● MODO ONLINE';
    $('heroStatus').textContent='★ AGUARDANDO JOGADORES';
    $('restartBtn').textContent='↩ Voltar ao solo';
    showOverlay('ARENA MULTIPLAYER','Jogue com <span>amigos!</span>',
      'Crie uma sala ou entre com o código de convite. O anfitrião inicia quando houver pelo menos 2 jogadores.',
      'AGUARDANDO JOGADORES',false,'Até 8 jogadores · partida online em tempo real');
  }
  function cycleSpectator(delta=1){
    if(!['spectating','online-spectating'].includes(phase)||!world)return;
    const alive=world.characters.filter(c=>c.alive);
    if(!alive.length)return;
    const index=alive.findIndex(c=>(onlineMode?c.netId:c.id)===spectatorTargetId);
    const target=alive[(index+delta+alive.length)%alive.length];
    spectatorTargetId=onlineMode?target.netId:target.id;camera.initialized=false;
    $('spectatorName').textContent=target.name;
  }
  function refreshTeamScore(state){
    const display=state.phase==='playing'&&state.mode!=='ffa'&&state.mode!=='story'&&Array.isArray(state.teams);
    $('teamScoreboard').hidden=!display;
    if(!display)return;
    for(const t of state.teams){
      $(t.team===0?'scoreSol':'scoreLua').textContent=`${t.alive}/${t.total}`;
      $(t.team===0?'pointsSol':'pointsLua').textContent=`${fnum(t.score)} pts · ${t.kills} KO`;
    }
  }
  function syncOnline(state,self){
    if(!onlineMode)return;
    onlinePlayerId=self;
    mapName=state.map||'forest';matchMode=state.mode||'ffa';arenaLayout=RULES.normalizeLayout(state.layout||'classic');
    storyMode=state.mode==='story';if(storyMode){storyPlayers=2;storyStage=STORY.clampStage(state.storyStage);}
    $('storyCoopTouch').hidden=true;$('storyExitBtn').hidden=!storyMode;
    if(state.cols!==COLS||state.rows!==ROWS||arenaSize!==(state.size||'medium'))setArenaDimensions(state.size||'medium',state.cols,state.rows);
    if(state.matchId&&state.matchId!==visualMatchId){resetDeathReport();FX.reset();threatCache=new Map();threatCacheAt=-100;visualMatchId=state.matchId;visualEventSeq=0;if(state.phase==='playing')beginLocalIntro();}
    const old=world?.characters||[];
    const oldSelf=old.find(c=>c.netId===self);
    const newSelf=state.characters.find(c=>c.netId===self);
    if(newSelf&&!newSelf.alive&&!lastDeathReport&&(oldSelf?.alive||state.phase==='finished'))
      showDeathCard(oldSelf||newSelf,newSelf.deathCause||{kind:'unknown'});
    const oldPositions=new Map(old.filter(c=>c.netId).map(c=>[c.netId,c]));
    const prevBombs=new Map((world?.bombs||[]).map(b=>[b.id,b]));
    const chars=state.characters.map(c=>{
      const prev=oldPositions.get(c.netId);
      const dx=prev?c.x-prev.x:0,dy=prev?c.y-prev.y:0;
      const direction=dx||dy?(Math.abs(dx)>=Math.abs(dy)?(dx>0?'right':'left'):(dy>0?'down':'up')):(prev?.facing||'down');
      return {...c,visualX:prev?prev.visualX:c.x,visualY:prev?prev.visualY:c.y,
        facing:direction,walkUntil:dx||dy?performance.now()/1000+Math.max(.16,(c.step||.185)*1.13):(prev?.walkUntil||0),drawJitter:c.id*.7};
    });
    world={tiles:state.tiles||world?.tiles,portals:state.portals||[],gimmicks:state.gimmicks||[],characters:chars,bombs:state.bombs.map(b=>{const prev=prevBombs.get(b.id);const jumped=prev&&(Math.abs(prev.x-b.x)+Math.abs(prev.y-b.y)>2);return {...b,visualX:!jumped&&prev?prev.visualX??b.x:b.x,visualY:!jumped&&prev?prev.visualY??b.y:b.y};}),flames:state.flames,
      items:new Map(state.items.map(p=>[key(p.x,p.y),p.type])),hiddenItems:new Map(),particles:[],crateGhosts:[],
      time:state.time,remaining:state.remaining,chaosExtreme:!!state.extreme,chaosHazards:state.chaosHazards||[],chaosWave:state.chaosWave||0,nextChaosWave:state.nextChaosWave||12,objectivesEnabled:!!state.objectivesEnabled,objective:state.objective||null,objectiveNextAt:state.objectiveNextAt||9,objectiveLastCapture:state.objectiveLastCapture||null,stormRing:state.stormRing,stormMode:state.stormMode||'blocks',stormAxis:state.stormAxis||0,stormDrops:state.stormFalls||[],overtime:state.overtime||0,
      storyScenery:storyMode?new Set(state.storyScenery||[]):null,storyPath:storyMode?(state.storyPath||[]):[],storyRegion:state.storyRegion};
    for(const event of state.events||[]){
      if(event.id<=visualEventSeq)continue;
      visualEventSeq=event.id;
      FX.emit(event.kind,event.x,event.y,{actor:event.actor,power:event.power});
      if(event.kind==='portal'&&event.actor===self){
        camera.initialized=false;playSfx('portal');
        const selfPos=world.characters.find(c=>c.netId===self);
        if(selfPos&&event.x===selfPos.x&&event.y===selfPos.y)markArrival(event.x,event.y);
      }
      if(event.kind==='plant'&&event.actor!==self)playSfx('drop');
      if(state.phase==='playing'&&['meteor','lava','stormCrate'].includes(event.kind))playSfx(event.kind);
      if(event.kind==='bombPortal')FX.emit('portal',event.x,event.y);
      if(state.phase==='playing'&&['explode','pickup','shield','crate','armor','dash','remote','crush'].includes(event.kind)){
        playSfx(({explode:'boom',pickup:'power',shield:'shield',crate:'crate',armor:'crate',dash:'dash',remote:'remote',crush:'crate'})[event.kind]);
      }
    }
    // Portals are instant travel, not a long interpolation across the arena.
    // Snap coordinates whenever the server reports a teleport for that actor.
    for(const event of state.events||[]){
      if(event.kind!=='portal'||event.id<=visualEventSeq-70)continue;
      const actor=world.characters.find(c=>c.netId===event.actor);
      if(actor){actor.visualX=actor.x;actor.visualY=actor.y;}
    }
    const me=world.characters.find(c=>c.netId===self);
    refreshTeamScore(state);updateBossHud();
    if(state.phase==='playing'){
      const spectating=me&&!me.alive;
      if(spectating){
        if(phase!=='online-spectating'){hideOverlay();message('👁 Você foi eliminado. Agora pode assistir aos sobreviventes!',2.8);held=[];touchDir=null;}
        phase='online-spectating';
        const alive=world.characters.filter(c=>c.alive);
        if(!alive.some(c=>c.netId===spectatorTargetId)){
          spectatorTargetId=alive.find(c=>c.team===me.team)?.netId||alive[0]?.netId||null;
          camera.initialized=false;
        }
        $('spectatorBar').hidden=false;document.body.classList.add('is-spectating');
        $('spectatorName').textContent=alive.find(c=>c.netId===spectatorTargetId)?.name||'Aguardando resultado';
      }else{
        if(phase!=='online-playing'){hideOverlay();message('💣 A partida começou!');playSfx('start');}
        phase='online-playing';$('spectatorBar').hidden=true;document.body.classList.remove('is-spectating');spectatorTargetId=null;
      }
    }
    if(me){$('heroStatus').textContent=me.alive?'★ NA PARTIDA':'👁 ASSISTINDO';}
    updateBossHud();updateHud();
  }
  function onlineResult(result,self){
    if(!onlineMode)return;
    // Resultado pode chegar após reconexão, sem o quadro intermediário da morte.
    const row=result.scoreboard?.find(p=>p.id===self);
    if(!lastDeathReport&&row?.alive===false){
      const actor=world?.characters.find(c=>c.netId===self)||row;
      showDeathCard(actor,row.deathCause||actor.deathCause||{kind:'unknown'});
    }
    if(result.mode==='story'){
      const completed=STORY.clampStage(result.stage),chapter=STORY.bossFor(completed);
      storyMode=true;storyPlayers=2;storyStage=completed;
      if(result.won){STORY.acceptOnlineWin(storyStorage(),completed);storyWon=true;playSfx('win');}
      else{storyWon=false;playSfx('lose');}
      renderStoryList();
      phase='online-result';held=[];touchDir=null;$('spectatorBar').hidden=true;document.body.classList.remove('is-spectating');
      $('bossHud').hidden=true;
      showOverlay(`🌐 CAMPANHA ONLINE · FASE ${completed+1}`,result.won?'A dupla <span>venceu!</span>':'A dupla <span>foi derrotada!</span>',result.won?`Fase concluída por ambos! ${chapter.bossActive?chapter.boss+' foi derrotado. ':''}O anfitrião pode iniciar a próxima fase na mesma sala.`:'A campanha continua nesta fase. O anfitrião pode reiniciar a tentativa sem gastar moedas.','AGUARDANDO O ANFITRIÃO',false,'Os dois jogadores recebem o progresso. Para continuar, abra o painel da sala.');
      ui.action.style.display='none';ui.overlay.classList.add(result.won?'outcome-victory':'outcome-defeat');
      if(!result.won)showResultDeathReport();updateHud();return;
    }
    phase='online-result';held=[];touchDir=null;$('spectatorBar').hidden=true;$('teamScoreboard').hidden=true;document.body.classList.remove('is-spectating');spectatorTargetId=null;
    const ownTeam=world?.characters.find(c=>c.netId===self)?.team;
    const winner=result.mode&&result.mode!=='ffa'?result.winnerTeam!==null&&result.winnerTeam===ownTeam:result.winnerId&&result.winnerId===self;
    const winnerChar=world?.characters.find(c=>result.mode&&result.mode!=='ffa'?c.team===result.winnerTeam:c.netId===result.winnerId);
    if(winnerChar)FX.emit('victory',winnerChar.x,winnerChar.y,{actor:winnerChar.netId});
    const myReward=result.rewards?.find(row=>row.id===self);
    const cloud=Boolean(APPEARANCE.getProfile().id);
    const coins=cloud?(myReward?.coins||0):APPEARANCE.earnOnline({matchId:result.matchId,coins:myReward?.coins||0,won:winner});
    const title=winner?(result.mode==='ffa'?'Você <span>venceu!</span>':'Seu time <span>venceu!</span>'):'Partida <span>encerrada!</span>';
    const scoreboard=[...(result.scoreboard||[])].sort((a,b)=>b.score-a.score)
      .map((p,i)=>`${i+1}º ${p.name}: ${fnum(p.score)} pts`).join(' · ');
    showOverlay('RESULTADO ONLINE',title,(winner?'Parabéns pela vitória! ':result.mode!=='ffa'&&result.winnerTeam!==null?`Time ${result.winnerTeam===0?'Sol':'Lua'} venceu. `:result.winnerName?`Vencedor: ${result.winnerName}. `:'A disputa teve um vencedor pelo critério de desempate. ')+`🪙 +${coins} moedas. `+scoreboard,
      'AGUARDANDO PRÓXIMA PARTIDA',false,'O anfitrião pode iniciar outra partida no painel da sala.');
    ui.action.style.display='none';
    ui.overlay.classList.add(winner?'outcome-victory':'outcome-defeat');
    $('outcomeSymbol').textContent=winner?'🏆':'✦';
    if(!winner)showResultDeathReport();
    if(winner)window.BoomArenaCharacterPreview?.showVictory(APPEARANCE.getSelection());
    playSfx(winner?'win':'lose');updateHud();
  }
  function returnSolo(){
    onlineMode=false;onlinePlayerId=null;spectatorTargetId=null;$('spectatorBar').hidden=true;$('teamScoreboard').hidden=true;document.body.classList.remove('is-spectating');held=[];touchDir=null;round=1;points=0;visualMatchId=null;visualEventSeq=0;FX.reset();
    ui.action.style.display='';ui.pause.disabled=false;
    $('restartBtn').textContent='↻ Reiniciar';ui.pause.textContent='Ⅱ Pausar';
    $('playerDot').textContent='● MODO SOLO';APPEARANCE.refresh();
    $('heroStatus').textContent='★ PRONTO PARA JOGAR';
    preview();showMenu();renderStoryList();$('bossHud').hidden=true;$('storyExitBtn').hidden=true;camera.initialized=false;
  }
  window.BoomArenaGame={
    stream:streamMode?{
      status:streamStatus,togglePause:streamTogglePause,
      changeCamera(){cameraMode=cameraMode==='full'?'follow':'full';camera.initialized=false;updateViewButton();},
      audioStatus(){return {music:musicVolume,sfx:sfxVolume,enabled:soundEnabled,playing:!!MUSIC?.status().playing};},
      setAudioMix(kind,value){
        if(kind!=='music'&&kind!=='sfx')return;
        const next=Math.max(0,Math.min(1,Number.isFinite(Number(value))?Number(value):0));
        if(kind==='music')musicVolume=next;else sfxVolume=next;
        try{localStorage.setItem(`vyron-boom-${kind}-volume`,String(next));}catch(_){}
        refreshAudioControls();
        if(soundEnabled)initAudio();
      },
      startAudio(){
        soundEnabled=true;
        try{localStorage.setItem('vyron-boom-sound','on');}catch(_){}
        refreshAudioControls();initAudio();
      },
      testExplosion(){
        soundEnabled=true;
        try{localStorage.setItem('vyron-boom-sound','on');}catch(_){}
        refreshAudioControls();initAudio();
        if(audio?.state==='running')playSfx('boom');
        else audio?.resume?.().then(()=>playSfx('boom')).catch(()=>{});
      }
    }:null,
    tiktok:tiktokMode?{
      join:ttJoin,order:ttOrder,perk:ttPerk,status:ttStatus,
      nextRound(){if(phase==='playing')finishTikTokRound();},
      autoBack(name,seconds){const c=ttFind(ttKey(name));if(c)c.ttAutoUntil=Math.max(c.ttAutoUntil||0,(world?.time||0)+Math.max(0,Number(seconds)||0));return !!c;},
      togglePause:streamTogglePause,
      /** Testes automáticos: avança o jogo sem desenhar (máx. 120 s por chamada). */
      _advance(seconds){const n=Math.round(Math.max(0,Math.min(120,Number(seconds)||0))*30);for(let i=0;i<n&&phase==='playing';i++)tick(1/30);streamMaintenance();return ttStatus();}
    }:null,
    onlineLobby(){storyMode=false;onlineMode=true;$('bossHud').hidden=true;$('storyExitBtn').hidden=true;onlineLobby();},
    syncOnline,
    onlineResult,
    returnSolo,
    pauseForShop(){if(phase==='playing'){pause();return true;}return false;},
    resumeFromShop(){if(phase==='paused')resume();},
    updateIdentity(n){if(onlineMode)$('heroName').textContent=n;},
    getPhase:()=>phase
  };
  window.addEventListener('boom:story-progress',renderStoryList);
  window.addEventListener('boom:appearance',()=>{if(!onlineMode&&world){const c=world.characters[0];if(c){const a=APPEARANCE.getSelection();c.animal=a.animal;c.skin=a.skin;c.accessory=a.accessory;c.mascotParts=a.mascotParts;c.trail=a.trail;c.mount=a.mount;c.name=APPEARANCE.getProfile().name;}}});
  $('spectatorPrev').addEventListener('click',()=>cycleSpectator(-1));
  $('spectatorNext').addEventListener('click',()=>cycleSpectator(1));
  $('spectatorExit').addEventListener('click',()=>{if(phase==='spectating')returnSolo();else if(phase==='online-spectating')$('leaveRoomBtn').click();});
  window.addEventListener('keydown',e=>{if(['spectating','online-spectating'].includes(phase)&&['KeyQ','KeyE'].includes(e.code)&&!e.repeat){cycleSpectator(e.code==='KeyQ'?-1:1);e.preventDefault();}});
  configureCanvas();if(!streamMode)bindControls();updateViewButton();preview();showMenu();renderStoryList();
  if(streamMode)startStreamExperience();
  lastFrame=performance.now();requestAnimationFrame(loop);
  if(!streamMode&&'serviceWorker' in navigator&&location.protocol.startsWith('http')){
    window.addEventListener('load',()=>navigator.serviceWorker.register('./sw.js').catch(()=>{}));
  }
  // Read-only state for basic automated browser checks.
  window.__boomArenaMusicStatus=()=>MUSIC?.status()||{mode:'synthetic'};
  window.__boomArenaStatus=()=>({availableMaps:RULES.MAPS.slice(),canvasPixels:canvas.width*canvas.height,terrainCache:!!floorCache,terrainCachePixels:floorCache?.width*floorCache?.height||0,phase,mode:onlineMode?'online':'solo',round,points,remaining:world?.remaining,alive:world?.characters.filter(c=>c.alive).length,player:world?.characters[0]&&{x:world.characters[0].x,y:world.characters[0].y,alive:world.characters[0].alive},bombs:world?.bombs.length,flames:world?.flames.length,map:mapName,difficulty,cols:COLS,rows:ROWS,arenaSize,arenaLayout,customMap:!!customMap,cameraZoom:camera.zoom,follow:isFollowing(),minimap:false,turnAssist:assistTurns,playerBuffs:MOTION.powers(world?.characters.find(c=>onlineMode?c.netId===onlinePlayerId:c.id===0)),warningTiles:threatCache.size,extreme:!!world?.chaosExtreme,chaosHazards:world?.chaosHazards?.length||0,chaosNextWave:world?.nextChaosWave||0,objective:world?.objective&&{x:world.objective.x,y:world.objective.y,progress:world.objective.progress,contested:world.objective.contested},objectiveNextAt:world?.objectiveNextAt,objectiveCaptures:world?.characters?.map(c=>c.objectivesCaptured||0),botRoles:world?.characters?.filter(c=>c.aiRole).map(c=>c.aiRole),dangerNotice:lastDangerLabel,sceneEffects:true,soloMode,matchMode,armored:world?.tiles.flat().filter(t=>t===3).length,crystals:world?.tiles.flat().filter(t=>t===4).length,graphics:graphicsQuality,eco:economical(),performance:PERF?.status(),focusArena,remixEnabled,botGoals:world?.characters.filter(c=>c.id>=(storyMode?storyPlayers:1)).map(c=>c.aiGoal),botPositions:world?.characters.filter(c=>c.id>=(storyMode?storyPlayers:1)).map(c=>({x:c.x,y:c.y,alive:c.alive,kills:c.kills||0,goal:c.aiGoal,stamina:+(c.stamina?.energy??100).toFixed(1),pace:c.aiMoveMode||'run',stance:c.aiStance||'balanced'})),sprites:SPRITES?.loadedCount?.()||0,accessory:world?.characters.find(c=>onlineMode?c.netId===onlinePlayerId:c.id===0)?.accessory||'none',trail:world?.characters.find(c=>onlineMode?c.netId===onlinePlayerId:c.id===0)?.trail||'normal',mount:world?.characters.find(c=>onlineMode?c.netId===onlinePlayerId:c.id===0)?.mount||'none',playerFacing:world?.characters[0]?.facing,shieldSupport:SHIELD.plan(shieldCareer),shieldCareer:SHIELD.normalize(shieldCareer),visualEffects:FX.status(),characterTransition:CHARACTER_ANIM?.size()||0,portals:world?.portals?.length||0,playerDash:onlineMode?world?.characters.find(c=>c.netId===onlinePlayerId)?.dash:world?.characters[0]?.dash,playerRemote:onlineMode?world?.characters.find(c=>c.netId===onlinePlayerId)?.remote:world?.characters[0]?.remote,spectating:phase==='spectating'||phase==='online-spectating',stormCrates:world?.tiles.flat().filter(t=>t===5).length||0,stormFalls:world?.stormDrops?.length||0,stormMode:world?.stormMode||'blocks',stormAxis:world?.stormAxis||0,overtime:world?.overtime||0,spectatorTargetId,teamScoreboard:!$('teamScoreboard').hidden,visualMatchId,deathReport:lastDeathReport?.reason||null,storyMode,storyStage,storyOnline:storyMode&&onlineMode,storyPlayers:storyMode?storyPlayers:0,storyHeroPositions:storyMode?world?.characters.slice(0,storyPlayers).map(c=>({id:c.id,x:c.x,y:c.y,alive:c.alive,range:c.range,shield:c.shield})):[],storyCoop:storyMode&&storyPlayers===2,storyContinueCost:STORY_COOP.continueCost(storyStage),storyCoins:APPEARANCE.localCoins(),storyStable:storyMode,storyEnemies:storyMode?world?.characters.filter(c=>c.id>=storyPlayers).length:0,storyRegion:storyMode?STORY.regionFor(storyStage).id:null,skullItems:world?.items?Array.from(world.items.values()).filter(v=>!!STORY.CURSES[v]).length:0,playerSlow:world?.characters?.[0]?world.time<(world.characters[0].slowUntil||0):false,playerWeak:world?.characters?.[0]?world.time<(world.characters[0].weakUntil||0):false,playerConfused:world?.characters?.[0]?world.time<(world.characters[0].confuseUntil||0):false,playerShocked:world?.characters?.[0]?world.time<(world.characters[0].shockUntil||0):false,playerCurses:world?.characters?.[0]?(STORY.activeCurses?.(world.characters[0],world.time)||[]):[],mountSprintReady:MOUNT_ART?.canSprint(world?.characters?.[0],world?.time,storyMode&&!onlineMode)||false,storyBoss:world?.characters.find(c=>c.boss)&&{name:world.characters.find(c=>c.boss).name,hp:world.characters.find(c=>c.boss).hp},selectedBomb:world?.characters[0]?.bombStyle,gimmicks:world?.gimmicks?.length||0,mascotParts:APPEARANCE.getSelection().mascotParts,flameRange:[FLAME_TIMING.MIN,FLAME_TIMING.MAX]});
})();

;

/* --- network.js --- */
/* VYRON BOOM ARENA — Alpha 2.2.8: equipes manuais e reconexão. */
(() => {
  'use strict';
  const $=id=>document.getElementById(id);
  const game=window.BoomArenaGame, cosmetics=window.BoomArenaCosmetics;
  const soloBtn=$('modeSoloBtn'), onlineBtn=$('modeOnlineBtn'), panel=$('onlinePanel');
  const name=$('onlineName'), code=$('roomCodeInput'), roomInfo=$('roomInfo'), roomRoster=$('roomRoster');
  const roomCode=$('roomCode'), status=$('onlineStatus'), actions=$('onlineRoomActions'),retryBtn=$('retryConnectionBtn');
  const createBtn=$('createRoomBtn'), joinBtn=$('joinRoomBtn'), leaveBtn=$('leaveRoomBtn'), startBtn=$('startRoomBtn'), copyBtn=$('copyCodeBtn');
  const mapControl=$('onlineMap'),sizeControl=$('onlineSize'),layoutControl=$('onlineLayout'),modeControl=$('onlineGameMode'),rank=$('onlineRanking');
  const botCountControl=$('onlineBotCount'),botDifficultyControl=$('onlineBotDifficulty'),extremeControl=$('onlineExtreme');
  let enabled=false,ws=null,identity=null,room=null,pending=null,lastDirection=null,lastQueued=null,avatarDirty=false,account=null,inQueue=false;
  let waitingResume=false,waitingRoom=false,achievementCatalog=[];
  let randomRoomCode=null,randomPending=false;
  const randomRoomBtn=$('randomRoomBtn'),randomRoomWait=$('randomRoomWait'),readyRoomBtn=$('roomReadyBtn');
  let countdownDeadline=0;
  let retryTimer=null,retryCount=0,latencyTimer=null,latencyCounter=0,latencySent=null,latencyMean=null,latencyJitter=0;
  const ROOM_TICKET='vyron-boom-room-ticket-v227';
  function readTicket(){try{return JSON.parse(sessionStorage.getItem(ROOM_TICKET)||'null');}catch(_){return null;}}
  function saveTicket(ticket){try{if(ticket)sessionStorage.setItem(ROOM_TICKET,JSON.stringify(ticket));else sessionStorage.removeItem(ROOM_TICKET);}catch(_){}}
  function showRetry(show){if(retryBtn)retryBtn.hidden=!show;}
  function scheduleRetry(){if(!enabled||retryTimer)return;showRetry(true);
    const delay=Math.min(8000,400*2**Math.min(retryCount++,5));
    retryTimer=setTimeout(()=>{retryTimer=null;if(enabled)connect();},delay);
    setStatus(`Conexão interrompida · tentando reconectar automaticamente... (${Math.ceil(delay/1000)}s)` ,true);
  }
  function beginSession(){
    const token=tokenRead();
    if(token&&!['auth_login','auth_register'].includes(pending?.type)){waitingResume=true;send({type:'auth_resume',token});}
    else doPending();
    send({type:'lobbies'});
  }
  const SESSION='vyron-boom-session-v22';
  const validCode=s=>String(s||'').toUpperCase().replace(/[^0-9A-F]/g,'').slice(0,6);
  const safeName=()=>name.value.trim().slice(0,16)||'Visitante';
  const setStatus=(text,bad=false)=>{status.textContent=text;status.classList.toggle('bad',bad);};
  const send=obj=>{if(ws?.readyState===WebSocket.OPEN)ws.send(JSON.stringify(obj));};
  function setPing(ms){
    const holder=$('pingMeter'),value=$('pingValue'),jitter=$('pingJitter');
    if(!holder||!value||!jitter)return;
    holder.hidden=!enabled;holder.dataset.quality=ms===null?'unknown':ms<90?'good':ms<180?'ok':'poor';
    value.textContent=ms===null?'— ms':Math.round(ms)+' ms';
    jitter.textContent=ms===null?'Sem medição':`Oscilação ${Math.round(latencyJitter)} ms`;
  }
  function pollPing(){
    if(!enabled||ws?.readyState!==WebSocket.OPEN)return;
    if(latencySent&&performance.now()-latencySent.at>6500){latencySent=null;setPing(null);}
    if(latencySent)return;
    latencySent={nonce:++latencyCounter,at:performance.now()};send({type:'latency_ping',nonce:latencySent.nonce});
  }
  function acceptPing(data){
    if(!latencySent||latencySent.nonce!==data.nonce)return;
    const elapsed=performance.now()-latencySent.at;latencySent=null;
    if(!Number.isFinite(elapsed)||elapsed<0||elapsed>20000)return;
    if(latencyMean!==null)latencyJitter=latencyJitter*.75+Math.abs(elapsed-latencyMean)*.25;
    latencyMean=latencyMean===null?elapsed:latencyMean*.7+elapsed*.3;setPing(latencyMean);
  }
  function tokenRead(){try{return localStorage.getItem(SESSION);}catch(_){return null;}}
  function tokenSave(token){try{if(token)localStorage.setItem(SESSION,token);else localStorage.removeItem(SESSION);}catch(_){}}
  function updateQueueView(message){
    $('queueBtn').hidden=inQueue;$('queueCancelBtn').hidden=!inQueue;
    $('queueBtn').disabled=Boolean(room)||!account;
    $('createPublicBtn').disabled=Boolean(room)||inQueue;
    $('queueStatus').textContent=message||(inQueue?'Procurando outro jogador...':account?'Clique em buscar para iniciar uma partida automática quando houver outro jogador.':'Entre na sua conta para participar de partidas competitivas.');
  }
  function showRandomRoomButton(info){
    const allowed=enabled&&!room&&!inQueue&&!randomPending&&info?.enabled===true&&Number(info.rooms)>0;
    randomRoomBtn.hidden=!allowed;randomRoomBtn.disabled=!allowed;
    if(allowed)randomRoomBtn.title=`${info.online} jogadores conectados · ${info.rooms} salas com vaga`;
  }
  function updateRandomRoomWait(){
    const active=enabled&&room&&room.phase!=='playing'&&room.visibility!=='matchmaking';
    randomRoomWait.hidden=!active;
    if(!active){$('roomAutoCountdown').hidden=true;readyRoomBtn.hidden=true;countdownDeadline=0;return;}
    const humans=room.players.filter(p=>!p.bot&&p.connected!==false).length;
    const total=room.maxPlayers||8;
    $('randomRoomType').textContent=randomRoomCode===room.code?'🎲 SALA ALEATÓRIA':room.mode==='story'?'📖 CAMPANHA MULTIPLAYER':'🌍 SALA MULTIPLAYER';
    $('randomRoomCode').textContent=room.code;
    $('randomRoomCount').textContent=`${humans} / ${total} jogadores conectados`;
    $('randomRoomMessage').textContent=room.phase==='finished'?'Rodada anterior encerrada. Aguardando o anfitrião iniciar outra partida.':humans>=total?'Sala cheia! Aguardando o anfitrião começar o jogo.':`Aguardando mais jogadores (${total-humans} vaga${total-humans===1?'':'s'}) ou o anfitrião iniciar a partida.`;
    const bar=$('randomRoomProgress');bar.setAttribute('aria-valuemax',String(total));bar.setAttribute('aria-valuenow',String(humans));
    $('randomRoomProgressFill').style.width=`${Math.max(0,Math.min(100,100*humans/total))}%`;
    const canReady=room.visibility==='public'&&room.phase==='lobby';
    const mine=room.players.find(p=>!p.bot&&p.id===identity);
    readyRoomBtn.hidden=!canReady||!mine;
    readyRoomBtn.disabled=!mine||mine.connected===false;
    readyRoomBtn.classList.toggle('is-ready',!!mine?.ready);
    readyRoomBtn.textContent=mine?.ready?'✓ PRONTO · CANCELAR':'✓ ESTOU PRONTO';
    const ready=room.players.filter(p=>!p.bot&&p.ready&&p.connected!==false).length;
    $('readyRoomCount').textContent=canReady?`${ready} de ${humans} jogador(es) pronto(s)`:'Aguardando o anfitrião';
    // Usa a diferença enviada pelo servidor para funcionar mesmo se o relógio do dispositivo estiver incorreto.
    countdownDeadline=room.autoStartAt?performance.now()+Math.max(0,room.autoStartAt-(room.serverTime||Date.now())):0;
    updateRoomCountdown();
  }
  function updateRoomCountdown(){
    const el=$('roomAutoCountdown');
    if(!room||room.phase!=='lobby'||!room.autoStartAt||randomRoomWait.hidden){el.hidden=true;return;}
    const left=Math.max(0,Math.ceil((countdownDeadline-performance.now())/1000));
    el.hidden=false;el.textContent=`▶ Início automático em ${left}s`;
    $('randomRoomMessage').textContent=room.autoStartKind==='full'?'Sala cheia! Preparando o início automático.':'Jogadores prontos! Preparando o início automático.';
  }
  function renderAccount(){
    $('accountGuest').hidden=Boolean(account);$('accountSigned').hidden=!account;
    $('accountUsername').textContent=account?.name||'';
    $('logoutBtn').disabled=Boolean(room)||inQueue;
    name.disabled=Boolean(room)||Boolean(account);
    if(account){name.value=account.name;$('accountMessage').textContent='Progresso online salvo neste servidor. Jogo solo permanece local.';}
    else $('accountMessage').textContent='Conta opcional. Sem e-mail. Para segurança, cadastro e login exigem HTTPS ou localhost.';
    renderAchievements();renderSocial();updateQueueView();
  }
  function renderAchievements(){
    const host=$('achievementPanel');host.replaceChildren();host.hidden=!account;
    if(!account)return;
    for(const a of achievementCatalog){const el=document.createElement('span'),done=account.achievements?.includes(a.id);
      el.className='alpha22-achievement'+(done?' done':'');el.textContent=(done?'🏅 ':'🔒 ')+a.title;el.title=a.detail;host.append(el);}
  }
  function renderSocial(){
    const host=$('alpha228Friends');host.hidden=!account;
    if(!account)return;
    const friends=$('friendsList');friends.replaceChildren();
    const names=account.friends||[];
    if(!names.length){const label=document.createElement('small');label.textContent='Você ainda não adicionou amigos.';friends.append(label);}
    for(const friend of names){const row=document.createElement('div');row.className='alpha228-inline';
      const span=document.createElement('span');span.textContent='👤 '+friend;row.append(span);
      if(room&&room.phase!=='playing'){const btn=document.createElement('button');btn.type='button';btn.className='online-small-btn';btn.textContent='CONVIDAR PARA SALA';btn.addEventListener('click',()=>send({type:'friend_invite',name:friend}));row.append(btn);}
      friends.append(row);}
    const requests=$('friendRequests');requests.replaceChildren();
    for(const requester of account.requests||[]){const row=document.createElement('div');row.className='alpha228-inline';
      const span=document.createElement('span');span.textContent=requester+' enviou um convite';
      const btn=document.createElement('button');btn.type='button';btn.className='online-small-btn';btn.textContent='ACEITAR';btn.addEventListener('click',()=>send({type:'friends_accept',name:requester}));row.append(span,btn);requests.append(row);}
    const recent=$('recentMatches');recent.replaceChildren();
    for(const m of account.recent||[]){const el=document.createElement('div');el.textContent=`${m.won?'🏆 Vitória':'🎮 Partida'} · ${m.mode==='ffa'?'Clássico':m.mode==='team2'?'2×2':'4×4'} · ${m.kills||0} eliminações · ${m.score||0} pts`;recent.append(el);}
    if(!(account.recent||[]).length)recent.textContent='Nenhuma partida online registrada ainda.';
  }
  function displayQuickChat(data){
    const host=$('quickChatLog');const line=document.createElement('div');
    const who=document.createElement('strong');who.textContent=data.name+': ';
    line.append(who,document.createTextNode(data.text));host.append(line);
    while(host.children.length>5)host.firstElementChild.remove();host.scrollTop=host.scrollHeight;
  }
  function onlineMode(on){
    enabled=on;panel.hidden=!on;setPing(null);showRetry(false);
    soloBtn.classList.toggle('active',!on);onlineBtn.classList.toggle('active',on);
    soloBtn.setAttribute('aria-pressed',String(!on));onlineBtn.setAttribute('aria-pressed',String(on));
    if(on){game.onlineLobby();setStatus('Crie uma sala, entre em uma sala pública ou faça login.');renderAccount();refreshRank();refreshLobbies();getSeason();connect();}
    else{
      if(room)send({type:'leave'});
      if(inQueue)send({type:'queue_leave'});
      room=null;inQueue=false;identity=null;lastDirection=null;lastQueued=null;account=null;waitingResume=false;waitingRoom=false;pending=null;randomRoomCode=null;randomPending=false;saveTicket(null);
      showRandomRoomButton(null);updateRandomRoomWait();
      closeSocket();cosmetics.setCloudProfile(null);game.returnSolo();renderRoom();renderAccount();
    }
  }
  function closeSocket(){showRetry(false);clearInterval(latencyTimer);latencyTimer=null;setPing(null);clearTimeout(retryTimer);retryTimer=null;retryCount=0;if(ws){ws.onclose=null;ws.onmessage=null;ws.onerror=null;try{ws.close();}catch(_){}ws=null;}}
  function doPending(){if(pending){const next=pending;pending=null;send(next);}}
  function connect(task){
    if(task){pending=task;if(['create','create_public','create_story','join','join_story','join_public','auth_login','auth_register','queue_join','join_random'].includes(task.type))saveTicket(null);}
    if(ws?.readyState===WebSocket.OPEN){if(!waitingResume)doPending();return;}
    if(ws?.readyState===WebSocket.CONNECTING)return;
    if(!['http:','https:'].includes(location.protocol)){setStatus('Para multiplayer, abra a versão hospedada no servidor Node.js.',true);showRetry(true);return;}
    const scheme=location.protocol==='https:'?'wss:':'ws:';
    try{ws=new WebSocket(scheme+'//'+location.host+'/ws');}
    catch(_){setStatus('Não foi possível criar a conexão.',true);showRetry(true);return;}
    showRetry(false);setStatus('Conectando ao servidor...');
    ws.onopen=()=>{
      showRetry(false);retryCount=0;latencyMean=null;latencyJitter=0;latencySent=null;clearInterval(latencyTimer);latencyTimer=setInterval(pollPing,2000);pollPing();
      setStatus('Conectado! Pronto para jogar.');
      send({type:'hello',name:safeName(),...cosmetics.getSelection()});
      const ticket=readTicket();
      if(ticket?.token&&ticket?.code&&!pending){waitingRoom=true;send({type:'resume_room',...ticket});}
      else beginSession();
    };
    ws.onmessage=e=>{
      let data;try{data=JSON.parse(e.data);}catch(_){return;}
      switch(data.type){
        case 'hello':identity=data.id;break;
        case 'latency_pong':acceptPing(data);break;
        case 'reconnect_ticket':saveTicket({code:data.code,token:data.token});break;
        case 'resume_room_ok':
          waitingRoom=false;identity=data.id;pending=null;inQueue=false;lastDirection=null;
          setStatus('Partida recuperada! Você voltou à mesma vaga.');break;
        case 'resume_room_failed':
          waitingRoom=false;saveTicket(null);room=null;lastDirection=null;
          renderRoom();game.onlineLobby();setStatus(data.message||'Não foi possível recuperar a partida.',true);
          beginSession();break;
        case 'auth':
          waitingResume=false;tokenSave(data.token);account=data.profile;cosmetics.setCloudProfile(account);
          try{window.BoomArenaStory?.syncOnlineProgress(localStorage,data.storyUnlocked);window.dispatchEvent(new Event('boom:story-progress'));}catch(_){}
          $('authPassword').value='';renderAccount();setStatus('Conta conectada e sincronizada!');doPending();refreshRank();break;
        case 'account':account=data.profile;cosmetics.setCloudProfile(account);renderAccount();break;
        case 'auth_logout':tokenSave(null);account=null;cosmetics.setCloudProfile(null);renderAccount();setStatus('Você saiu da sua conta.');break;
        case 'room':
          if(room?.code!==data.code)$('quickChatLog').replaceChildren();
          room=data;inQueue=false;randomPending=false;renderRoom();renderSocial();updateQueueView();
          showRandomRoomButton(null);updateRandomRoomWait();
          if(avatarDirty&&data.phase!=='playing'){avatarDirty=false;send({type:'avatar',...cosmetics.getSelection()});}
          const current=data.players.find(p=>p.id===identity);if(current)game.updateIdentity(current.name);
          if(data.phase==='lobby'){game.onlineLobby();setStatus(data.mode==='story'?`Campanha online · Sala ${data.code} · convide mais um jogador.`:`${data.visibility==='public'?'Sala pública':'Sala'} ${data.code}: aguardando jogadores.`);}
          if(data.phase==='playing')setStatus(data.mode==='story'?`História online · fase ${data.storyStage+1} · Sala ${data.code}`:`Partida em andamento · Sala ${data.code}`);
          if(data.phase==='finished')setStatus('Rodada encerrada. O anfitrião pode iniciar outra.');
          break;
        case 'queue':inQueue=Boolean(data.queued);updateQueueView(inQueue?`Buscando partida... ${data.size||1} jogador(es) na fila.`:undefined);showRandomRoomButton(null);break;
        case 'lobbies':renderLobbies(data.rooms||[],data.queued||0);showRandomRoomButton(data.quickJoin);break;
        case 'random_room_assigned':randomPending=false;randomRoomCode=data.code;setStatus(`Sala aleatória encontrada: ${data.code}. Aguardando os jogadores ou o anfitrião iniciar.`);break;
        case 'quick_chat':displayQuickChat(data);break;
        case 'friend_invitation':{
          const host=$('friendInvites');host.replaceChildren();
          const label=document.createElement('span');label.textContent=`${data.from} convidou você para a sala ${data.code}. `;
          const button=document.createElement('button');button.type='button';button.className='online-small-btn';button.textContent='ENTRAR NA SALA';
          button.disabled=Boolean(room)||inQueue;
          button.addEventListener('click',()=>{if(room||inQueue)return;code.value=data.code;connect({type:'join',name:safeName(),code:data.code,...cosmetics.getSelection()});host.replaceChildren();});
          host.append(label,button);setStatus(`Convite de ${data.from} recebido!`);break;}
        case 'friend_invitation_sent':setStatus(data.online?`Convite enviado a ${data.name}.`:`${data.name} não está online agora.`);break;
        case 'state':game.syncOnline(data,identity);break;
        case 'result':game.onlineResult(data,identity);refreshRank();break;
        case 'left':saveTicket(null);room=null;randomRoomCode=null;randomPending=false;renderRoom();updateRandomRoomWait();game.onlineLobby();updateQueueView();setStatus('Você saiu da sala.');refreshLobbies();break;
        case 'error':
          if(randomPending){randomPending=false;refreshLobbies();}
          if(waitingResume){waitingResume=false;tokenSave(null);account=null;cosmetics.setCloudProfile(null);renderAccount();doPending();}
          setStatus(data.message||'Erro no servidor.',true);$('accountMessage').textContent=data.message||'Não foi possível autenticar.';
          break;
      }
    };
    ws.onerror=()=>setStatus('Servidor indisponível. Tentarei reconectar...',true);
    ws.onclose=()=>{
      if(!enabled)return;
      ws=null;lastDirection=null;inQueue=false;waitingResume=false;waitingRoom=false;clearInterval(latencyTimer);latencyTimer=null;latencySent=null;setPing(null);
      if(!readTicket()){room=null;identity=null;randomRoomCode=null;randomPending=false;game.onlineLobby();}
      renderRoom();updateRandomRoomWait();showRandomRoomButton(null);renderAccount();scheduleRetry();
    };
  }
  function renderRoom(){
    const joined=Boolean(room);
    panel.classList.toggle('match-active',room?.phase==='playing');
    roomInfo.hidden=!joined;actions.hidden=!joined;
    updateRandomRoomWait();
    createBtn.disabled=joined||inQueue;joinBtn.disabled=joined||inQueue;name.disabled=joined||Boolean(account);code.disabled=joined||inQueue;
    if(!joined){roomRoster.replaceChildren();$('teamSelection').hidden=true;updateQueueView();renderAccount();return;}
    roomCode.textContent=room.code;mapControl.value=room.map;sizeControl.value=room.size||'medium';layoutControl.value=room.layout||'classic';extremeControl.checked=!!room.extreme;
    const storyOption=modeControl.querySelector('option[value="story"]');if(room.mode==='story'&&!storyOption){const option=document.createElement('option');option.value='story';option.textContent='📖 História cooperativa';modeControl.append(option);}
    if(room.mode!=='story'&&storyOption)storyOption.remove();modeControl.value=room.mode||'ffa';
    mapControl.disabled=room.mode==='story'||room.hostId!==identity||room.phase==='playing';sizeControl.disabled=mapControl.disabled;layoutControl.disabled=mapControl.disabled;modeControl.disabled=mapControl.disabled;
    botCountControl.disabled=mapControl.disabled||room.visibility==='matchmaking'||room.mode==='story';botDifficultyControl.disabled=botCountControl.disabled;extremeControl.disabled=botCountControl.disabled;
    botCountControl.value=String(room.botCount||0);botDifficultyControl.value=room.botDifficulty||'normal';roomRoster.replaceChildren();
    for(const p of room.players){const li=document.createElement('li');
      const dot=document.createElement('span');dot.className='roster-animal';dot.textContent={hamster:'🐹',rabbit:'🐰',fox:'🦊',cat:'🐱',mascot:'🤖'}[p.animal]||'🐹';dot.title=p.skin||'classic';
      const label=document.createElement('span');label.textContent=(p.bot?'🤖 ':'')+(p.id===identity?'Você · ':'')+p.name+(p.ready&&room.phase==='lobby'?' ✓ PRONTO':'');
      const tag=document.createElement('small');tag.textContent=(p.id===room.hostId?'★ ':'')+(room.mode==='story'?(p.bot?'👾 INIMIGO':'🤝 ALIADO'):room.mode!=='ffa'?(p.team===0?'☀ SOL':'🌙 LUA'):(p.id===room.hostId?'ANFITRIÃO':''));
      li.classList.toggle('offline',p.connected===false);li.classList.toggle('cpu-roster',!!p.bot);li.append(dot,label,tag);roomRoster.append(li);}
    const isTeam=room.mode!=='ffa'&&room.mode!=='story';
    const selectBox=$('teamSelection');selectBox.hidden=!isTeam||room.phase==='playing'||room.visibility==='matchmaking';
    const mine=room.players.find(p=>p.id===identity)?.team;
    const capacity=room.mode==='team2'?2:4;
    for(const team of [0,1]){
      const btn=$(team===0?'teamSolBtn':'teamLuaBtn');
      const count=room.players.filter(p=>p.team===team).length;
      $(team===0?'teamSolCount':'teamLuaCount').textContent=`${count}/${capacity}`;
      btn.classList.toggle('selected',mine===team);
      btn.disabled=mine===team||room.players.filter(p=>!p.bot&&p.team===team).length>=capacity||room.phase==='playing';
    }
    startBtn.hidden=room.hostId!==identity||room.visibility==='matchmaking';
    const required=room.mode==='team2'?4:room.mode==='team4'?8:2;
    startBtn.disabled=(room.mode==='story'?room.players.filter(p=>!p.bot&&p.connected!==false).length<2:room.players.filter(p=>p.connected!==false).length<required)||room.phase==='playing';
    startBtn.textContent=room.mode==='story'?(room.phase==='finished'?`↻ ${room.storyStage+1}ª FASE / TENTAR DE NOVO`:room.phase==='playing'?'CAMPANHA EM ANDAMENTO':`▶ INICIAR FASE ${room.storyStage+1} · 2 JOGADORES`):room.phase==='finished'?'↻ NOVA PARTIDA':room.phase==='playing'?'PARTIDA EM ANDAMENTO':`▶ INICIAR (${room.players.length}/${room.maxPlayers})`;
    $('onlineBotHint').textContent=`${room.players.filter(p=>p.bot).length} bots IA · ${room.players.filter(p=>!p.bot).length} humanos · dificuldade ${ {easy:'Iniciante',normal:'Normal',hard:'Desafio'}[room.botDifficulty]||'Normal'}${room.extreme?' · CAOS EXTREMO':''}`;
    $('roomPhase').textContent=room.phase==='lobby'?'Aguardando':room.phase==='playing'?'Jogando':'Resultado';
    $('roomPlayersCount').textContent=room.players.length+' / '+room.maxPlayers;
    updateQueueView();renderAccount();
  }
  function renderLobbies(rooms,queued){
    const box=$('publicLobbies');box.replaceChildren();
    if(!rooms.length){box.textContent='Nenhuma sala pública agora. Você pode criar uma.';return;}
    for(const item of rooms){const card=document.createElement('div');card.className='alpha22-lobby';
      const detail=document.createElement('span'),main=document.createElement('strong'),meta=document.createElement('small');
      main.textContent=`${{forest:'🌿 Floresta',desert:'☀ Deserto',frost:'❄ Gelo',volcano:'🌋 Vulcão',ruins:'🏛 Ruínas',neon:'🌌 Neon',chaos:'☢️ Caos Total'}[item.map]||'Arena'} · ${item.code}`;
      meta.textContent=`${item.players} pessoas + ${item.bots||0} bots / ${item.maxPlayers} vagas${item.extreme?' · ☢ EXTREMO':''} · ${({'small':'19×13','medium':'25×17','large':'35×25','chaos':'45×31'})[item.size]||'25×17'} · ${{ffa:'Todos por si',team2:'2×2',team4:'4×4'}[item.mode]||'Clássico'} · ${item.phase==='finished'?'Revanche':'Aguardando'}`;
      detail.append(main,meta);const btn=document.createElement('button');btn.type='button';btn.className='online-small-btn';btn.textContent='ENTRAR';
      btn.disabled=Boolean(room)||inQueue;btn.addEventListener('click',()=>{connect({type:'join_public',name:safeName(),code:item.code,...cosmetics.getSelection()});});
      card.append(detail,btn);box.append(card);}
  }
  async function copyInvite(){
    if(!room)return;
    const isLocal=/^(localhost|127\.0\.0\.1|\[::1\])$/.test(location.hostname);
    const invite=isLocal?room.code:(location.origin+location.pathname+'?sala='+room.code);
    try{await navigator.clipboard.writeText(invite);setStatus('Convite copiado!');}
    catch(_){setStatus('Código: '+room.code);}
  }
  async function refreshRank(){
    if(!['http:','https:'].includes(location.protocol))return;
    try{const resp=await fetch('/api/ranking?season=current',{cache:'no-store'});if(!resp.ok)throw Error();
      const data=await resp.json();rank.replaceChildren();
      if(!data.ranking?.length){const li=document.createElement('li');li.textContent='Ainda não há partidas ranqueadas nesta temporada.';rank.append(li);return;}
      for(const [i,row] of data.ranking.entries()){const li=document.createElement('li'),username=document.createElement('span'),pts=document.createElement('b');
        username.textContent=`${i+1}. ${row.name}`;pts.textContent=`${row.wins} vitória${row.wins===1?'':'s'}`;li.append(username,pts);rank.append(li);}
    }catch(_){rank.replaceChildren();const li=document.createElement('li');li.textContent='Ranking indisponível sem servidor.';rank.append(li);}
  }
  async function getSeason(){
    try{const res=await fetch('/api/season',{cache:'no-store'});if(!res.ok)return;
      const data=await res.json();achievementCatalog=data.achievements||[];
      $('seasonLabel').textContent='Temporada '+data.season;renderAchievements();
    }catch(_){}
  }
  async function refreshLobbies(){
    if(!['http:','https:'].includes(location.protocol))return;
    try{const resp=await fetch('/api/lobbies',{cache:'no-store'});if(!resp.ok)return;
      const data=await resp.json();renderLobbies(data.rooms||[],data.queued||0);showRandomRoomButton(data.quickJoin);
    }catch(_){$('publicLobbies').textContent='As salas ficam disponíveis quando o servidor estiver online.';}
  }
  function saveName(){if(account)return;cosmetics.setNickname(safeName());try{localStorage.setItem('vyron-player-name',safeName());}catch(_){}}
  const secureAuth=()=>location.protocol==='https:'||['localhost','127.0.0.1','[::1]'].includes(location.hostname);
  function authenticate(type){
    if(!secureAuth()){setStatus('Cadastro e login exigem HTTPS. Em desenvolvimento, use localhost.',true);return;}
    const username=$('authUsername').value.trim(),password=$('authPassword').value;
    if(!/^[\p{L}\p{N}_-]{3,16}$/u.test(username)){setStatus('Nome da conta: 3 a 16 caracteres, sem espaços.',true);return;}
    if(password.length<8){setStatus('Sua senha precisa de pelo menos 8 caracteres.',true);return;}
    if(room||inQueue){setStatus('Saia da sala ou fila antes de entrar em outra conta.',true);return;}
    tokenSave(null);connect({type,username,password});
    // Não persistir senha. O campo é apagado assim que a mensagem for enviada.
    if(ws?.readyState===WebSocket.OPEN&&!waitingResume)$('authPassword').value='';
  }
  retryBtn?.addEventListener('click',()=>{if(!enabled)return;clearTimeout(retryTimer);retryTimer=null;if(ws?.readyState===WebSocket.CONNECTING)return;connect();});
  soloBtn.addEventListener('click',()=>{if(enabled)onlineMode(false);});
  onlineBtn.addEventListener('click',()=>{if(!enabled)onlineMode(true);});
  $('loginBtn').addEventListener('click',()=>authenticate('auth_login'));
  $('registerBtn').addEventListener('click',()=>authenticate('auth_register'));
  $('authPassword').addEventListener('keydown',e=>{if(e.key==='Enter')authenticate('auth_login');});
  $('logoutBtn').addEventListener('click',()=>{if(room||inQueue)return;tokenSave(null);send({type:'auth_logout'});});
  createBtn.addEventListener('click',()=>{saveName();connect({type:'create',name:safeName(),map:mapControl.value,size:sizeControl.value,layout:layoutControl.value,mode:modeControl.value,botCount:Number(botCountControl.value),botDifficulty:botDifficultyControl.value,extreme:extremeControl.checked,...cosmetics.getSelection()});});
  $('createPublicBtn').addEventListener('click',()=>{saveName();connect({type:'create_public',name:safeName(),map:mapControl.value,size:sizeControl.value,layout:layoutControl.value,mode:modeControl.value,botCount:Number(botCountControl.value),botDifficulty:botDifficultyControl.value,extreme:extremeControl.checked,...cosmetics.getSelection()});});
  joinBtn.addEventListener('click',()=>{const target=validCode(code.value);if(target.length!==6){setStatus('Digite o código de seis caracteres.',true);return;}
    saveName();connect({type:'join',name:safeName(),code:target,...cosmetics.getSelection()});});
  readyRoomBtn.addEventListener('click',()=>{if(room?.visibility==='public'&&room.phase==='lobby'){const mine=room.players.find(p=>p.id===identity);if(mine)send({type:'room_ready',ready:!mine.ready});}});
  setInterval(()=>{if(enabled&&!randomRoomWait.hidden&&room?.autoStartAt)updateRoomCountdown();},250);
  randomRoomBtn.addEventListener('click',()=>{
    if(room||inQueue||randomPending||randomRoomBtn.hidden)return;
    saveName();randomRoomCode=null;randomPending=true;randomRoomBtn.hidden=true;
    setStatus('🎲 Procurando uma sala pública com vaga...');
    connect({type:'join_random',name:safeName(),...cosmetics.getSelection()});
  });
  $('randomRoomLeaveBtn').addEventListener('click',()=>{
    if(!room)return;
    send({type:'leave'});randomRoomCode=null;randomPending=false;updateRandomRoomWait();setStatus('Saindo da sala aleatória...');
  });
  $('queueBtn').addEventListener('click',()=>{if(!account){setStatus('Entre na sua conta para usar a busca competitiva.',true);return;}connect({type:'queue_join'});});
  $('queueCancelBtn').addEventListener('click',()=>{send({type:'queue_leave'});inQueue=false;updateQueueView();});
  $('refreshLobbiesBtn').addEventListener('click',()=>{refreshLobbies();connect({type:'lobbies'});});
  leaveBtn.addEventListener('click',()=>{if(!room)return;send({type:'leave'});saveTicket(null);room=null;randomRoomCode=null;randomPending=false;lastDirection=null;renderRoom();game.onlineLobby();setStatus('Você saiu da sala.');refreshLobbies();});
  startBtn.addEventListener('click',()=>{if(room?.hostId===identity)send({type:'start'});});
  copyBtn.addEventListener('click',copyInvite);
  $('friendRequestBtn').addEventListener('click',()=>{const n=$('friendName').value.trim();if(n)send({type:'friends_request',name:n});});
  $('friendRefreshBtn').addEventListener('click',()=>send({type:'friends_refresh'}));
  $('quickChatSend').addEventListener('click',()=>{if(room)send({type:'quick_chat',index:Number($('quickChatSelect').value)});});
  $('teamSolBtn').addEventListener('click',()=>send({type:'select_team',team:0}));
  $('teamLuaBtn').addEventListener('click',()=>send({type:'select_team',team:1}));
  function syncChaosRoomControls(){
    if(mapControl.value!=='chaos')return;
    sizeControl.value='chaos';layoutControl.value='chaos';modeControl.value='ffa';extremeControl.checked=true;botCountControl.value='11';
    if(room?.hostId===identity&&room.phase!=='playing'){send({type:'map',map:'chaos'});send({type:'size',size:'chaos'});send({type:'layout',layout:'chaos'});send({type:'mode',mode:'ffa'});send({type:'chaos_extreme',enabled:true});send({type:'bots_config',count:11,difficulty:botDifficultyControl.value});}
  }
  sizeControl.addEventListener('change',()=>{if(room?.hostId===identity&&room.phase!=='playing')send({type:'size',size:sizeControl.value});});
  layoutControl.addEventListener('change',()=>{if(room?.hostId===identity&&room.phase!=='playing')send({type:'layout',layout:layoutControl.value});});
  mapControl.addEventListener('change',()=>{if(mapControl.value==='chaos')syncChaosRoomControls();else{extremeControl.checked=false;if(room?.hostId===identity&&room.phase!=='playing')send({type:'map',map:mapControl.value});}});
  extremeControl.addEventListener('change',()=>{if(room?.hostId===identity&&room.phase!=='playing')send({type:'chaos_extreme',enabled:extremeControl.checked});});
  modeControl.addEventListener('change',()=>{if(room?.hostId===identity&&room.phase!=='playing')send({type:'mode',mode:modeControl.value});});
  const sendBotConfig=()=>{if(room?.hostId===identity&&room.phase!=='playing')send({type:'bots_config',count:Number(botCountControl.value),difficulty:botDifficultyControl.value});};
  botCountControl.addEventListener('change',sendBotConfig);botDifficultyControl.addEventListener('change',sendBotConfig);
  code.addEventListener('input',()=>{code.value=validCode(code.value);});
  $('refreshRankingBtn').addEventListener('click',refreshRank);
  const urlCode=validCode(new URLSearchParams(location.search).get('sala'));
  if(urlCode.length===6){saveTicket(null);code.value=urlCode;onlineMode(true);setStatus('Convite recebido. Entre na sala pelo botão ENTRAR.');}
  else if(readTicket()?.code){onlineMode(true);setStatus('Recuperando automaticamente a sala anterior...');}
  window.addEventListener('boom:appearance',()=>{if(room){if(room.phase!=='playing')send({type:'avatar',...cosmetics.getSelection()});else avatarDirty=true;}});
  setInterval(()=>{if(enabled&&room?.phase!=='playing'){refreshLobbies();refreshRank();}},10000);
  name.value=cosmetics.getProfile().name==='Visitante'?'':cosmetics.getProfile().name;
  renderAccount();updateQueueView();
  window.BoomArenaNetwork={
    get selfId(){return identity;},
    isOnline:()=>enabled,isPlaying:()=>enabled&&room?.phase==='playing',
    createOnlineStory(stage){if(!enabled)onlineMode(true);if(room||inQueue){setStatus('Saia da sala anterior para criar uma campanha.',true);return;}saveName();connect({type:'create_story',stage,name:safeName(),...cosmetics.getSelection()});},
    joinOnlineStory(raw){const target=validCode(raw);if(target.length!==6){setStatus('Digite o código de seis caracteres.',true);return;}if(!enabled)onlineMode(true);if(room||inQueue){setStatus('Saia da sala atual antes de entrar na campanha.',true);return;}saveName();connect({type:'join_story',code:target,name:safeName(),...cosmetics.getSelection()});},
    setDirection(dir,queued=null){if(!enabled||room?.phase!=='playing'||game.getPhase()==='online-spectating')return;if(lastDirection===dir&&lastQueued===queued)return;lastDirection=dir;lastQueued=queued;send({type:'move',dir,queued});},
    placeBomb(){if(enabled&&room?.phase==='playing'&&game.getPhase()!=='online-spectating')send({type:'bomb'});},
    cycleBombStyle(){if(enabled&&room?.phase==='playing'&&game.getPhase()!=='online-spectating')send({type:'bomb_style',style:'next'});},
    useAbility(action){if(enabled&&room?.phase==='playing'&&game.getPhase()!=='online-spectating'&&['dash','remote'].includes(action))send({type:'ability',action});},
    sendProfileAction(action){if(!account){setStatus('Entre para salvar skins na conta.',true);return;}send(action);},
    refreshRank,leave:()=>onlineMode(false)
  };
})();

;

/* --- map-editor.js --- */
/* VYRON Boom Arena Alpha 2.3.2 — browser-only editable map layouts. */
(()=>{
  'use strict';
  const R=window.BoomArenaRules;
  const $=id=>document.getElementById(id);
  const modal=$('mapEditorModal'),canvas=$('mapEditorCanvas'),ctx=canvas.getContext('2d');
  const storageKey='vyron-boom-custom-maps-v232';
  let size='medium',tiles=[],brush=0,drawing=false,history=[],name='Minha Arena';
  const side=27;
  const colors=['#357e6e','#8dabb6','#bc8359','#b7a4c8','#55bdd8'];
  const meta=()=>R.ARENA_SIZES[size];
  const starts=()=>R.spawnsFor(size);
  const protectedCells=()=>new Set(starts().flatMap(([x,y])=>[[x,y],[x+1,y],[x-1,y],[x,y+1],[x,y-1]].map(([a,b])=>`${a},${b}`)));
  const safeStore=()=>{try{const v=JSON.parse(localStorage.getItem(storageKey)||'{}');return v&&typeof v==='object'&&!Array.isArray(v)?v:{};}catch(_){return {};}};
  function status(s,bad=false){$('mapEditorStatus').textContent=s;$('mapEditorStatus').style.color=bad?'#ffc099':'#9ce8d3';}
  function generate(clear=false){
    const generated=R.makeArena(Math.random,{size,map:'forest',dynamic:false,layout:'classic'}).tiles;
    tiles=clear?generated.map((row,y)=>row.map((v,x)=>x===0||y===0||x===meta().cols-1||y===meta().rows-1||v===1?1:0)):generated;
    // Clear every spawn and the adjacent routes, preserving fixed pillars and the outer wall.
    for(const [sx,sy] of starts())for(const [dx,dy] of [[0,0],[1,0],[-1,0],[0,1],[0,-1]]){
      const x=sx+dx,y=sy+dy;if(tiles[y]?.[x]!==undefined&&tiles[y][x]!==1)tiles[y][x]=0;
    }
    history=[];draw();
  }
  function draw(){
    const {cols,rows}=meta();canvas.width=cols*side;canvas.height=rows*side;
    ctx.fillStyle='#091926';ctx.fillRect(0,0,canvas.width,canvas.height);
    for(let y=0;y<rows;y++)for(let x=0;x<cols;x++){
      const v=tiles[y]?.[x]??0,px=x*side,py=y*side;
      ctx.fillStyle=colors[v];ctx.fillRect(px+1,py+1,side-2,side-2);
      if(v===1){ctx.fillStyle='#b6ccd9';ctx.fillRect(px+3,py+3,side-6,5);}
      if(v===2){ctx.fillStyle='#f8bd83';ctx.fillRect(px+4,py+5,side-8,4);ctx.fillRect(px+side/2-1,py+4,3,side-8);}
      if(v===3){ctx.strokeStyle='#e6d8ff';ctx.lineWidth=2;ctx.strokeRect(px+5,py+5,side-10,side-10);}
      if(v===4){ctx.fillStyle='#c0f8ff';ctx.beginPath();ctx.moveTo(px+side/2,py+3);ctx.lineTo(px+side-4,py+side/2);ctx.lineTo(px+side/2,py+side-3);ctx.lineTo(px+4,py+side/2);ctx.closePath();ctx.fill();}
    }
    ctx.fillStyle='#fff2ae';ctx.font='bold 15px system-ui';ctx.textAlign='center';ctx.textBaseline='middle';
    starts().forEach(([x,y])=>{ctx.fillStyle='#246b64';ctx.fillRect(x*side+1,y*side+1,side-2,side-2);ctx.fillStyle='#ffeb99';ctx.fillText('★',x*side+side/2,y*side+side/2);});
  }
  function put(x,y){
    const {cols,rows}=meta();if(x<=0||y<=0||x>=cols-1||y>=rows-1)return;
    if(protectedCells().has(`${x},${y}`))return;
    if(tiles[y][x]===brush)return;
    history.push({x,y,previous:tiles[y][x]});if(history.length>100)history.shift();
    tiles[y][x]=brush;
    draw();
  }
  function pointer(e){
    const rect=canvas.getBoundingClientRect();
    const x=Math.floor((e.clientX-rect.left)*canvas.width/rect.width);
    const y=Math.floor((e.clientY-rect.top)*canvas.height/rect.height);
    put(Math.floor(x/side),Math.floor(y/side));
  }
  function open(){
    const previous=safeStore()[size];
    if(previous&&R.validateCustom(previous.tiles,size).ok){tiles=previous.tiles.map(row=>row.slice());name=previous.name||name;$('customMapName').value=name;}
    else generate(false);
    $('editorSize').value=size;draw();
    modal.hidden=false;modal.setAttribute('aria-hidden','false');document.body.classList.add('map-editor-open');
    $('closeMapEditor').focus();status('Pinte o mapa. Use Salvar e depois Usar no modo solo.');
  }
  function close(){modal.hidden=true;modal.setAttribute('aria-hidden','true');document.body.classList.remove('map-editor-open');$('openMapEditor').focus();}
  function payload(){return {version:1,size,name:String($('customMapName').value||'Minha Arena').slice(0,32),tiles:tiles.map(row=>row.slice())};}
  function save(){
    const result=R.validateCustom(tiles,size);
    if(!result.ok){status(result.error,true);return false;}
    try{const store=safeStore();store[size]=payload();localStorage.setItem(storageKey,JSON.stringify(store));status(`💾 Mapa ${size} salvo com ${tiles.length*tiles[0].length} quadrados.`);return true;}
    catch(_){status('Armazenamento indisponível. Use Exportar JSON para guardar o mapa.',true);return false;}
  }
  $('openMapEditor').addEventListener('click',open);
  $('closeMapEditor').addEventListener('click',close);
  modal.addEventListener('click',e=>{if(e.target===modal)close();});
  window.addEventListener('keydown',e=>{if(e.key==='Escape'&&!modal.hidden){e.stopPropagation();close();}});
  $('editorSize').addEventListener('change',e=>{
    size=R.normalizeSize(e.target.value);const prev=safeStore()[size];
    if(prev&&R.validateCustom(prev.tiles,size).ok){tiles=prev.tiles.map(row=>row.slice());$('customMapName').value=prev.name||'Minha Arena';draw();}
    else generate(false);
    status(`Tamanho alterado: ${meta().cols}×${meta().rows}.`);
  });
  $('editorBrushes').addEventListener('click',e=>{
    const button=e.target.closest('button[data-brush]');if(!button)return;
    brush=Number(button.dataset.brush);
    $('editorBrushes').querySelectorAll('button').forEach(b=>b.classList.toggle('selected',b===button));
  });
  canvas.addEventListener('pointerdown',e=>{if(e.button!==0)return;e.preventDefault();drawing=true;canvas.setPointerCapture(e.pointerId);pointer(e);});
  canvas.addEventListener('pointermove',e=>{if(drawing)pointer(e);});
  for(const event of ['pointerup','pointercancel','lostpointercapture'])canvas.addEventListener(event,()=>{drawing=false;});
  $('editorRandom').addEventListener('click',()=>{generate(false);status('Nova base gerada. Edite e salve quando estiver pronto.');});
  $('editorClear').addEventListener('click',()=>{generate(true);status('Interior limpo, com paredes estruturais e pontos de início seguros.');});
  $('editorUndo').addEventListener('click',()=>{const last=history.pop();if(last){tiles[last.y][last.x]=last.previous;draw();}});
  $('editorSave').addEventListener('click',save);
  $('editorUse').addEventListener('click',()=>{const valid=R.validateCustom(tiles,size);if(!valid.ok){status(valid.error,true);return;}
    save();document.dispatchEvent(new CustomEvent('boom:custom-map',{detail:{size,tiles:valid.tiles,name:$('customMapName').value}}));
    close();
    // Solo mode is selected explicitly; multiplayer always uses server-generated arenas.
    document.getElementById('modeSoloBtn')?.click();
  });
  $('editorExport').addEventListener('click',()=>{
    const valid=R.validateCustom(tiles,size);if(!valid.ok){status(valid.error,true);return;}
    const data=JSON.stringify(payload());$('editorJson').value=data;
    const blob=new Blob([data],{type:'application/json'}),url=URL.createObjectURL(blob),a=document.createElement('a');
    a.href=url;a.download=`vyron-mapa-${size}.json`;document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),1500);
    status('Mapa exportado em JSON. O conteúdo também está na caixa abaixo.');
  });
  $('editorImport').addEventListener('click',()=>{
    try{
      const raw=$('editorJson').value;if(raw.length>12000)throw Error('Arquivo grande demais.');
      const parsed=JSON.parse(raw);if(parsed.version!==1||!Object.hasOwn(R.ARENA_SIZES,parsed.size))throw Error('Formato ou tamanho desconhecido.');
      const valid=R.validateCustom(parsed.tiles,parsed.size);if(!valid.ok)throw Error(valid.error);
      size=parsed.size;tiles=valid.tiles;name=String(parsed.name||'Arena importada').slice(0,32);
      $('editorSize').value=size;$('customMapName').value=name;history=[];draw();status('Mapa importado e validado. Clique em Salvar ou Usar.');
    }catch(e){status('Importação recusada: '+e.message,true);}
  });
  generate(false);
  window.BoomArenaMapEditor={getStatus:()=>({size,cols:meta().cols,rows:meta().rows,brush,valid:R.validateCustom(tiles,size).ok})};
})();

;
