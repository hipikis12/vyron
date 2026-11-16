if(typeof window!=='undefined')window.BOOM_STREAM_EDITION=true;
/* VYRON BOOM STREAM — orquestração pura de torneios de 6 bots e 24 capítulos. */
(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;if(root)root.BoomArenaStreamDirector=api;})(typeof window!=='undefined'?window:null,function(){
  'use strict';
  const NAMES=['Pipoca','Nuvem','Tico','Mimi','Foguinho','Bolota','Estrela','Rubi','Faísca','ZigZag','Biscoito','Luna','Lince','Trovão','Ninja','Jujuba','Pixel','Raio'];
  const SKINS=['mint','sunset','galaxy','gold','prism','ember','glacier','obsidian','aurora','chaos-storm','chaos-magma','chaos-eclipse'];
  const ACCESSORIES=['scarf','goggles','flower','cap','bandana','headphones','crown','pirate','halo','wings','storm-visor','magma-helm','void-crown'];
  const MOUNTS=['turtle','wolf','griffin','dragon','storm-wolf','lava-dragon','void-griffin','none'];
  const TRAILS=['stars','bubbles','sparks','leaves','chaos-sparks','chaos-flame','chaos-runes'];
  const SPECIES=['hamster','rabbit','fox','cat','mascot'];
  function shuffled(items,random=Math.random){const list=items.slice();for(let i=list.length-1;i>0;i--){const v=Math.max(0,Math.min(.999999,Number(random())||0));const j=Math.floor(v*(i+1));[list[i],list[j]]=[list[j],list[i]];}return list;}
  function create(maps,chapters=24,random=Math.random){
    if(!Array.isArray(maps)||!maps.length||new Set(maps).size!==maps.length)throw Error('Mapas devem ser únicos e não vazios');
    if(!Number.isInteger(chapters)||chapters<1)throw Error('Campanha inválida');
    let cycle=1,order=shuffled(maps,random),index=0,chapter=0,retries=0,totalMatches=0;
    const champions=[];
    function current(){return index<order.length?{kind:'arena',map:order[index],mapIndex:index+1,mapTotal:order.length,cycle,attempt:1}:{kind:'story',chapter,chapterNumber:chapter+1,chapterTotal:chapters,cycle,attempt:retries+1};}
    function finish(result){
      const now=current();totalMatches++;
      const won=Boolean(result?.won);
      if(now.kind==='arena'){
        champions.push({map:now.map,name:String(result?.winner||'Sem vencedor'),cycle});index++;
      }else if(won){chapter++;retries=0;}
      else retries++;
      if(index>=order.length&&chapter>=chapters){cycle++;order=shuffled(maps,random);index=0;chapter=0;retries=0;champions.length=0;}
      return {completed:now,won,cycle,totalMatches};
    }
    return {current,finish,champions:()=>champions.slice(),snapshot:()=>({cycle,mapOrder:order.slice(),mapIndex:index,chapter,retries,totalMatches}),get cycle(){return cycle;}};
  }
  // Edição de streaming: 65% das decisões de fuga seguem o plano ótimo;
  // nos outros 35%, o bot prefere uma direção alternativa já validada como
  // transitável. Não altera velocidade nem permite atravessar obstáculos.
  const ESCAPE_ACCURACY=.65;
  function escapeDirection(optimal,legalDirections=[],random=Math.random){
    if(!Array.isArray(optimal)||optimal.length!==2)return optimal;
    const alternatives=(Array.isArray(legalDirections)?legalDirections:[]).filter(dir=>
      Array.isArray(dir)&&dir.length===2&&
      (dir[0]!==optimal[0]||dir[1]!==optimal[1]));
    if(!alternatives.length)return optimal;
    const raw=Number(typeof random==='function'?random():0);
    const roll=Number.isFinite(raw)?Math.max(0,Math.min(.999999999,raw)):0;
    if(roll<ESCAPE_ACCURACY)return optimal;
    const index=Math.min(alternatives.length-1,Math.floor((roll-ESCAPE_ACCURACY)/(1-ESCAPE_ACCURACY)*alternatives.length));
    return alternatives[index];
  }
  function costumes(count,random=Math.random,seed=0){
    const names=shuffled(NAMES,random);
    const mounts=shuffled(MOUNTS.filter(id=>id!=='none'),random);
    const output=[];
    for(let i=0;i<count;i++){
      const pick=list=>list[Math.max(0,Math.min(list.length-1,Math.floor((Number(random())||0)*list.length)))];
      output.push({name:names[(seed+i)%names.length],animal:SPECIES[(seed+i)%SPECIES.length],skin:pick(SKINS),accessory:pick(ACCESSORIES),mount:mounts[(seed+i)%mounts.length],trail:pick(TRAILS)});
    }
    return output;
  }
  return Object.freeze({create,shuffled,costumes,escapeDirection,ESCAPE_ACCURACY,NAMES,SKINS,MOUNTS,ACCESSORIES,TRAILS});
});
