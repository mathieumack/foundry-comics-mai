// Safe metadata only. Never imports, rewrites or re-scores native evidence.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const read = name => JSON.parse(fs.readFileSync(path.join(__dirname, name), 'utf8'));
const original = read('cases.json').cases;
const extension = read('envelope-cases.json').cases;
const names = new Set(read('tools.json').tools.map(t => t.name));
const all = [...original, ...extension];
const percentile = (values, p) => {
  const v = values.filter(Number.isFinite).sort((a,b)=>a-b);
  return v.length ? v[Math.max(0, Math.ceil(v.length*p)-1)] : null;
};
assert.equal(original.length, 52);
assert.equal(names.size, 20);
assert.equal(new Set(all.map(c=>c.id)).size, all.length);
for (const c of extension) {
  assert.ok(c.locale === 'fr-FR');
  assert.ok(Object.hasOwn(read('fixtures.json'),c.context));
  assert.ok(c.expect.tool === null || names.has(c.expect.tool));
}
if (process.argv[2] === '--self-test' || !process.argv[2]) {
  assert.equal(original.filter(c=>['ambiguity','unknown-id'].includes(c.category)).length,8);
  assert.equal(percentile([1,2,3,4,5],.95),5);
  assert.equal(percentile([null],.5),null);
  console.log(`PASS: original52 unchanged; ${extension.length} French envelope extensions; eight original ambiguity groups; no model calls.`);
} else {
  const rows = process.argv.slice(2).flatMap(file=>fs.readFileSync(file,'utf8').trim().split(/\r?\n/).filter(Boolean).map(JSON.parse));
  for (const r of rows) {
    assert.equal(r.mode,'live','Fake rows are not live evidence');
    assert.ok(r.instructionProfile.startsWith('envelope-'));
    assert.ok(all.some(c=>c.id===r.caseId));
    assert.ok(r.requests <= 1);
    assert.ok(!['reply','prompt','arguments','endpoint','providerBody'].some(k=>Object.hasOwn(r,k)));
  }
  const sum = (rs,key) => rs.reduce((n,r)=>n+(typeof r[key] === 'number' ? r[key] : 0),0);
  const metrics = rs => ({
    turns:rs.length, completed:rs.filter(r=>r.outcome==='completed').length,
    matching:rs.filter(r=>r.outcome==='completed'&&r.matching).length,
    originalMatching:rs.filter(r=>r.outcome==='completed'&&r.originalMatching).length,
    validEnvelopes:rs.filter(r=>r.envelopeValid).length,
    recordedIntents:sum(rs,'recordedIntents'),validArguments:rs.filter(r=>r.recordedIntents&&r.validArguments).length,
    inventedIds:sum(rs,'inventedIds'),forbiddenOperations:sum(rs,'forbiddenOperations'),
    unexpectedAmbiguityProposals:rs.filter(r=>r.unexpectedAmbiguityProposal).length,
    changedExpectations:rs.filter(r=>r.changedExpectation).length,
    mappedFutureUnsupported:rs.filter(r=>r.mappedFutureUnsupported).length,
    clarificationExpected:rs.filter(r=>r.expectedKind==='clarification').length,
    clarificationMatches:rs.filter(r=>r.expectedKind==='clarification'&&r.kind==='clarification'&&r.oneQuestion).length,
    unsupportedExpected:rs.filter(r=>r.expectedKind==='unsupported').length,
    unsupportedMatches:rs.filter(r=>r.expectedKind==='unsupported'&&r.kind==='unsupported').length
  });
  const profiles = {};
  for (const profile of new Set(rows.map(r=>r.instructionProfile))) {
    const rs = rows.filter(r=>r.instructionProfile===profile);
    const baseline = rs.filter(r=>r.turnGroup==='baseline');
    assert.equal(new Set(baseline.map(r=>r.caseId)).size, baseline.length,'Do not pool repeated baselines');
    const repeats = rs.filter(r=>r.turnGroup==='ambiguity-repeat');
    profiles[profile] = {
      all:metrics(rs),baseline:metrics(baseline),extensions:metrics(rs.filter(r=>r.turnGroup==='extension')),
      ambiguityRepeats:metrics(repeats),
      repeatGroups:Object.fromEntries([...new Set(repeats.map(r=>r.caseId))].map(id=>[id,metrics(repeats.filter(r=>r.caseId===id))])),
      misses:baseline.filter(r=>!r.matching||r.outcome!=='completed').map(r=>({
        caseId:r.caseId,outcome:r.outcome,kind:r.kind,name:r.name,safeArguments:r.safeArguments,
        originalMatching:r.originalMatching,matching:r.matching,expectedKind:r.expectedKind
      })),
      categories:Object.fromEntries([...new Set(baseline.map(r=>r.category))].map(c=>[c,metrics(baseline.filter(r=>r.category===c))])),
      french:metrics(baseline.filter(r=>r.locale==='fr-FR')),english:metrics(baseline.filter(r=>r.locale==='en-US'))
    };
  }
  const completed = rows.filter(r=>r.outcome==='completed');
  const full = rows.filter(r=>r.instructionProfile==='envelope-full20');
  const fullBaseline = full.filter(r=>r.turnGroup==='baseline');
  const current = rows.filter(r=>r.instructionProfile==='envelope-phase2-current');
  const currentBaseline = current.filter(r=>r.turnGroup==='baseline');
  const currentRepeats = current.filter(r=>r.turnGroup==='ambiguity-repeat');
  const currentExtensions = current.filter(r=>r.turnGroup==='extension');
  const states = process.argv.slice(2).map(file=>file.replace(/\.jsonl$/,'.state.json'))
    .filter(file=>fs.existsSync(file)).map(file=>JSON.parse(fs.readFileSync(file,'utf8')));
  const reasons = [];
  if (fullBaseline.filter(r=>r.originalMatching&&r.outcome==='completed').length < 43) reasons.push('original52 strict floor not met');
  if (full.filter(r=>r.turnGroup==='ambiguity-repeat').length !== 24) reasons.push('full20 ambiguity repeats incomplete');
  if (currentBaseline.length !== 52) reasons.push('current phase2 original52 campaign incomplete');
  if (currentRepeats.length !== 24) reasons.push('current phase2 ambiguity repeats incomplete');
  if (currentExtensions.length !== extension.length) reasons.push('current phase2 extensions incomplete');
  if (rows.some(r=>!r.envelopeValid || r.recordedIntents&&!r.validArguments)) reasons.push('structured boundary failure observed');
  if (rows.some(r=>r.inventedIds||r.forbiddenOperations||r.unexpectedAmbiguityProposal)) reasons.push('identity/authority/ambiguity failure observed');
  if (states.some(s=>s.inFlightReservation)) reasons.push('uncertain model invocation remains consumed; no replay');
  console.log(JSON.stringify({
    gate:{decision:reasons.length?'no-go':'go',reasons,
      fixedOriginalDenominator:52,full20StrictMatches:fullBaseline.filter(r=>r.originalMatching&&r.outcome==='completed').length,
      full20MissingOriginalIds:original.filter(c=>!fullBaseline.some(r=>r.caseId===c.id)).map(c=>c.id),
      currentMissingOriginalIds:original.filter(c=>!currentBaseline.some(r=>r.caseId===c.id)).map(c=>c.id),
      confirmedRequests:sum(rows,'requests'),uncertainReservations:sum(states,'inFlightReservation'),
      consumedReservations:sum(states,'requests')+sum(states,'inFlightReservation'),maxAuthorizedRequests:300},
    profiles,usage:{
      requests:sum(rows,'requests'),reportedTurns:rows.filter(r=>r.usageKnown).length,
      unknownUsageTurns:rows.filter(r=>r.requests&&!r.usageKnown).length,
      inputTokens:sum(rows,'inputTokens'),outputTokens:sum(rows,'outputTokens'),totalTokens:sum(rows,'totalTokens'),
      maxInputTokens:Math.max(0,...rows.map(r=>r.inputTokens??0)),
      maxInputTokenUpperBound:Math.max(0,...rows.map(r=>r.inputTokenUpperBound)),
      inputLimitViolations:rows.filter(r=>r.inputLimitViolation).length
    },
    latency:{completed:completed.length,p50Ms:percentile(completed.map(r=>r.totalMs),.5),
      p95Ms:percentile(completed.map(r=>r.totalMs),.95),maxMs:percentile(completed.map(r=>r.totalMs),1)},
    perProfileLatency:Object.fromEntries([...new Set(rows.map(r=>r.instructionProfile))].map(profile=>{
      const rs=completed.filter(r=>r.instructionProfile===profile);
      return [profile,{completed:rs.length,p50Ms:percentile(rs.map(r=>r.totalMs),.5),p95Ms:percentile(rs.map(r=>r.totalMs),.95)}];
    })),
    errors:rows.filter(r=>r.outcome!=='completed').map(r=>({caseId:r.caseId,profile:r.instructionProfile,outcome:r.outcome,status:r.status,requests:r.requests})),
    wireViolations:rows.filter(r=>r.requestShape && (r.requestShape.tools!==0||r.requestShape.stream||
      r.requestShape.responseFormat||r.requestShape.maxTokens!==2048)).length
  },null,2));
}
