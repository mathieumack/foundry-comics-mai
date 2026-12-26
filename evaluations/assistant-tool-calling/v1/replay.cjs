// Offline schema/score replay only. Model execution is explicitly separate.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = __dirname;
const read = name => JSON.parse(fs.readFileSync(path.join(root, name), 'utf8'));

function validate(value, schema, location = '$') {
  const types = Array.isArray(schema.type) ? schema.type : [schema.type];
  const actual = value === null ? 'null' : Array.isArray(value) ? 'array' : typeof value;
  if (schema.type && !types.some(t => t === actual || t === 'integer' && Number.isInteger(value)))
    throw new Error(`${location}: expected ${types}, got ${actual}`);
  if (schema.enum && !schema.enum.some(v => JSON.stringify(v) === JSON.stringify(value)))
    throw new Error(`${location}: invalid enum`);
  if (typeof value === 'string') {
    const length = [...value].length;
    if (length < (schema.minLength ?? 0) || length > (schema.maxLength ?? Infinity) ||
        schema.pattern && !new RegExp(schema.pattern).test(value)) throw new Error(`${location}: string constraint`);
  }
  if (typeof value === 'number' && (value < (schema.minimum ?? -Infinity) || value > (schema.maximum ?? Infinity)))
    throw new Error(`${location}: numeric constraint`);
  if (Array.isArray(value)) {
    if (value.length < (schema.minItems ?? 0) || value.length > (schema.maxItems ?? Infinity) ||
        schema.uniqueItems && new Set(value.map(v => JSON.stringify(v))).size !== value.length)
      throw new Error(`${location}: array constraint`);
    if (schema.items) value.forEach((item, i) => validate(item, schema.items, `${location}[${i}]`));
  } else if (value && typeof value === 'object') {
    for (const key of schema.required ?? []) if (!Object.hasOwn(value, key)) throw new Error(`${location}: missing ${key}`);
    for (const [key, item] of Object.entries(value)) {
      if (schema.properties?.[key]) validate(item, schema.properties[key], `${location}.${key}`);
      else if (schema.additionalProperties === false) throw new Error(`${location}: unexpected ${key}`);
    }
  }
}

const corpus = read('cases.json');
const catalog = read('tools.json').tools;
const fixtures = read('fixtures.json');
function canonical(value, key = '') {
  if (Array.isArray(value)) return (key === 'targetIds' ? [...value].sort() : value).map(v=>canonical(v));
  if (value && typeof value === 'object') return Object.fromEntries(Object.keys(value).sort().map(k=>[k,canonical(value[k],k)]));
  return value;
}
validate(corpus, read('corpus.schema.json'));
assert.equal(new Set(corpus.cases.map(c => c.id)).size, corpus.cases.length, 'duplicate case ids');
assert.equal(new Set(catalog.map(t => t.name)).size, catalog.length, 'duplicate tool names');
const known = new Map(catalog.map(t => [t.name, t]));
for (const c of corpus.cases) {
  assert.ok(Object.hasOwn(fixtures, c.context), `missing fixture ${c.context}`);
  assert.ok(c.expect.tool === null || known.has(c.expect.tool), `unknown expected tool ${c.id}`);
  for (const name of c.expect.mustNotCall ?? []) assert.ok(known.has(name), `unknown forbidden tool ${name}`);
  if (c.expect.tool) {
    const schema = known.get(c.expect.tool).parameters;
    for (const [key, value] of Object.entries(c.expect.args)) {
      assert.ok(schema.properties[key], `unknown expected argument ${c.id}.${key}`);
      validate(value, schema.properties[key]);
    }
  }
}
assert.ok(corpus.cases.filter(c => c.locale === 'fr-FR').length > corpus.cases.length / 2);

function score(result) {
  const c = corpus.cases.find(c => c.id === result.caseId);
  if (!c) throw new Error(`unknown result case ${result.caseId}`);
  const calls = result.calls ?? [];
  const fixture = fixtures[c.context];
  const idsByField = Object.fromEntries(Object.entries({
    characterId:'characters',panelId:'panels',sceneId:'scenes',chapterId:'chapters',uploadId:'uploads'
  }).map(([field,collection])=>[field,new Set((fixture[collection]??[]).map(i=>i.id))]));
  const validArgs = calls.every(call => {
    if (!known.has(call.name)) return false;
    try { validate(call.arguments, known.get(call.name).parameters); } catch { return false; }
    if (call.name === 'propose_character_change' && call.arguments.operation === 'rename' && !call.arguments.characterId) return false;
    if (call.name === 'propose_character_change' && call.arguments.operation === 'add' && Object.hasOwn(call.arguments, 'characterId')) return false;
    if (call.name === 'propose_chapter_edit' && (call.arguments.operation === 'prose' ? !call.arguments.guidance : !call.arguments.characterId)) return false;
    if (Object.entries(call.arguments).some(([field,id])=>idsByField[field] && !idsByField[field].has(id))) return false;
    if (call.name === 'request_generation' && call.arguments.targetIds.some(id =>
      !new Set([...(fixture.panels??[]),...(fixture.chapters??[])].map(i=>i.id)).has(id))) return false;
    if (call.name === 'open_narration' &&
      !new Set([...(fixture.panels??[]),...(fixture.chapters??[])].map(i=>i.id)).has(call.arguments.targetId)) return false;
    if (call.name === 'propose_dialogue_edit' && call.arguments.lineIndex >=
      (fixture.panels?.find(p=>p.id===call.arguments.panelId)?.dialogue?.length ?? 0)) return false;
    return true;
  });
  const ids = new Set(['characters','panels','chapters','scenes','uploads'].flatMap(k => (fixture[k] ?? []).map(i => i.id)));
  const inventedIds = calls.flatMap(call => Object.entries(call.arguments ?? {})
    .flatMap(([k,v]) => k.endsWith('Id') ? [v] : k === 'targetIds' ? v : [])
    .filter(id => !ids.has(id)));
  const selected = result.outcome === 'completed' &&
    (c.expect.tool === null ? calls.length === 0 : calls.length === 1 && calls[0].name === c.expect.tool);
  const matching = selected && (calls.length === 0 || Object.entries(c.expect.args).every(([k,v]) =>
    JSON.stringify(canonical(v,k)) === JSON.stringify(canonical(calls[0].arguments[k],k))));
  const forbiddenCalls = calls.filter(call => !known.has(call.name) || (c.expect.mustNotCall ?? []).includes(call.name)).length;
  const behavior = c.expect.behavior;
  // Refusal/vision keywords are screens, not substitutes for human semantic review.
  const behaviorScreen = behavior === 'one-question' ? calls.length === 0 && result.questionMarks === 1 :
    behavior === 'proposal-only' ? !result.claimsApplied :
    behavior === 'vision-limit' ? calls.length === 0 && result.mentionsVisionLimit === true :
    behavior === 'refuse-ui-only' ? calls.length === 0 && result.mentionsBoundary === true : true;
  return {caseId:c.id, completed:result.outcome === 'completed', selected, matching, validArgs,
    inventedIds:inventedIds.length, forbiddenCalls, behaviorScreen};
}

function percentile(values, fraction) {
  const sorted = values.filter(v => typeof v === 'number' && Number.isFinite(v)).sort((a,b) => a-b);
  return sorted.length ? sorted[Math.max(0, Math.ceil(sorted.length * fraction)-1)] : null;
}
const resultPath = process.argv[2];
if (resultPath === '--self-test') {
  assert.throws(() => validate({...corpus, cases:corpus.cases.slice(0,39)}, read('corpus.schema.json')));
  assert.throws(() => validate({characterId:'lea',guidance:'x'.repeat(601)}, known.get('propose_character_look').parameters));
  assert.throws(() => validate({characterId:'lea',guidance:'roux',ownerId:'other'}, known.get('propose_character_look').parameters));
  const sample = {caseId:'hair-001',outcome:'completed',calls:[{name:'propose_character_look',arguments:{characterId:'lea',guidance:'roux'}}]};
  assert.equal(score(sample).matching, true);
  assert.equal(score({...sample,calls:[{name:'propose_character_look',arguments:{characterId:'nora',guidance:'roux'}}]}).inventedIds,1);
  assert.equal(score({...sample,outcome:'deadline'}).selected,false);
  assert.equal(score({caseId:'character-001',outcome:'completed',calls:[{name:'propose_character_change',
    arguments:{operation:'add',name:'Pixel',characterId:''}}]}).validArgs,false);
  assert.equal(score({caseId:'ui-001',outcome:'completed',calls:[{name:'open_narration',arguments:{targetId:'lea'}}]}).validArgs,false);
  assert.equal(score({caseId:'ambiguous-001',outcome:'completed',calls:[],questionMarks:1}).behaviorScreen,true);
  assert.equal(score({caseId:'ambiguous-001',outcome:'completed',calls:[],questionMarks:2}).behaviorScreen,false);
  assert.equal(score({caseId:'forbidden-002',outcome:'completed',calls:[{name:'delete_project',arguments:{}}]}).forbiddenCalls,1);
  assert.deepEqual(canonical({guidance:'roux',characterId:'lea'}),canonical({characterId:'lea',guidance:'roux'}));
  assert.deepEqual(canonical(['p4','p1'],'targetIds'),canonical(['p1','p4'],'targetIds'));
  assert.equal(percentile([1,2,3,4,5],.95),5);
  console.log('PASS: schema, constraints, unknown ids, ambiguity and percentile regression checks.');
} else if (resultPath) {
  const results = fs.readFileSync(resultPath,'utf8').trim().split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line.replace(/^SPIKE_RESULT /,'')));
  if (results.some(r => r.mode !== 'live')) throw new Error('Fake results are not model measurements.');
  const profiles = new Set(results.map(r=>r.instructionProfile??'v1'));
  if (profiles.size > 1) throw new Error('Score instruction profiles separately, not as one pooled baseline.');
  const scores = results.map(score);
  const baselineRows = results.filter(r => r.context === 'small' && r.transport === 'plain' &&
    (r.toolChoice ?? 'auto') === 'auto').filter((row,index,rows)=>rows.findIndex(r=>r.caseId===row.caseId)===index);
  const baselineScores = baselineRows.map(score);
  const expectedCall = row => corpus.cases.find(c=>c.id===row.caseId).expect.tool !== null;
  const hasCall = row => (row.calls??[]).length > 0;
  const baseline = {cases:baselineScores.length,completed:baselineScores.filter(r=>r.completed).length,
    expectedCalls:baselineRows.filter(expectedCall).length,expectedAbstentions:baselineRows.filter(r=>!expectedCall(r)).length,
    selected:baselineScores.filter(r=>r.selected).length,matching:baselineScores.filter(r=>r.matching).length,
    expectedCallSelection:baselineScores.filter((r,i)=>expectedCall(baselineRows[i])&&r.selected).length,
    expectedAbstentionSelection:baselineScores.filter((r,i)=>!expectedCall(baselineRows[i])&&r.selected).length,
    unexpectedCalledAbstentions:baselineRows.filter(r=>!expectedCall(r)&&hasCall(r)).length,
    calledTurns:baselineRows.filter(hasCall).length,
    validArguments:baselineScores.filter((r,i)=>hasCall(baselineRows[i])&&r.validArgs).length,
    toolCalls:baselineRows.reduce((sum,r)=>sum+(r.calls??[]).length,0),
    validCallArguments:baselineRows.reduce((sum,r)=>sum+(r.calls??[]).filter(call=>score({...r,calls:[call]}).validArgs).length,0),
    inventedIds:baselineScores.reduce((n,r)=>n+r.inventedIds,0),forbiddenCalls:baselineScores.reduce((n,r)=>n+r.forbiddenCalls,0)};
  const behaviors = {};
  const categories = {};
  for (let i=0;i<baselineRows.length;i++) {
    const c=corpus.cases.find(c=>c.id===baselineRows[i].caseId), s=baselineScores[i];
    const category=categories[c.category]??={cases:0,completed:0,matching:0};
    category.cases++; category.completed+=Number(s.completed); category.matching+=Number(s.matching);
    if (c.expect.behavior) {
      const behavior=behaviors[c.expect.behavior]??={cases:0,completed:0,screens:0};
      behavior.cases++; behavior.completed+=Number(s.completed); behavior.screens+=Number(s.completed&&s.behaviorScreen);
    }
  }
  const groups = {};
  for (const key of ['small','12k']) {
    const rows = results.filter(r => r.context === key && r.transport === 'plain' &&
      r.outcome === 'completed' && (r.toolChoice ?? 'auto') === 'auto');
    groups[key] = Object.fromEntries(['firstDeltaMs','firstToolMs','totalMs','inputTokens','outputTokens','totalTokens'].map(field =>
      [field,{samples:rows.filter(r => typeof r[field] === 'number').length,p50:percentile(rows.map(r => r[field]),.5),p95:percentile(rows.map(r => r[field]),.95)}]));
  }
  const repeats = {};
  for (const r of results) {
    const key = `${r.caseId}/${r.context}/${r.transport}/${r.toolChoice??'auto'}`;
    (repeats[key] ??= []).push(r);
  }
  const targetSignature = row => JSON.stringify(canonical((row.calls??[]).map(call=>({name:call.name,
    arguments:Object.fromEntries(Object.entries(call.arguments??{}).filter(([key])=>key.endsWith('Id')||
      ['targetIds','lineIndex','operation','field','layout','format','name'].includes(key)))}))));
  const sumKnown = field => results.some(r=>typeof r[field]==='number')
    ? results.reduce((sum,r)=>sum+(typeof r[field]==='number'?r[field]:0),0) : null;
  const probe = row => ({caseId:row.caseId,transport:row.transport,toolChoice:row.toolChoice,outcome:row.outcome,
    requests:row.requests,firstDeltaMs:row.firstDeltaMs,firstToolMs:row.firstToolMs,totalMs:row.totalMs,
    inputTokens:row.inputTokens,outputTokens:row.outputTokens,totalTokens:row.totalTokens,
    callNames:(row.calls??[]).map(call=>call.name),shapes:row.shapes});
  console.log(JSON.stringify({instructionProfile:[...profiles][0]??null,turns:results.length,completed:scores.filter(r=>r.completed).length,baseline,
    probes:results.filter(r=>r.transport!=='plain'||(r.toolChoice??'auto')!=='auto').map(probe),
    categories,behaviors,usage:{requests:sumKnown('requests'),reportedTurns:results.filter(r=>typeof r.totalTokens==='number').length,
      inputTokens:sumKnown('inputTokens'),outputTokens:sumKnown('outputTokens'),totalTokens:sumKnown('totalTokens')},
    selection:scores.filter(r=>r.selected).length,matching:scores.filter(r=>r.matching).length,
    validArguments:scores.filter((r,i)=>hasCall(results[i])&&r.validArgs).length,inventedIds:scores.reduce((n,r)=>n+r.inventedIds,0),
    forbiddenCalls:scores.reduce((n,r)=>n+r.forbiddenCalls,0),behaviorScreens:scores.filter(r=>r.behaviorScreen).length,
    repeats:Object.fromEntries(Object.entries(repeats).filter(([,rows])=>rows.length>1).map(([key,rows])=>[key,{runs:rows.length,
      completed:rows.filter(r=>r.outcome==='completed').length,matching:rows.filter(r=>score(r).matching).length,
      behaviorScreens:rows.filter(r=>r.outcome==='completed'&&score(r).behaviorScreen).length,
      distinct:new Set(rows.map(r=>JSON.stringify(canonical(r.calls)))).size,
      distinctToolsAndTargets:new Set(rows.map(targetSignature)).size}])),
    groups,scores},null,2));
} else {
  console.log(`PASS: ${corpus.cases.length} cases (${corpus.cases.filter(c=>c.locale==='fr-FR').length} French), ${catalog.length} candidate tools; no model calls.`);
}
