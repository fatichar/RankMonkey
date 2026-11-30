import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

const publish = resolve(process.argv[2]);
const state = await mkdtemp(join(tmpdir(), "rankmonkey-smoke-"));
const app = spawn("dotnet", [join(publish, "RankMonkey.Web.dll")], {
    cwd: publish,
    env: {
        ...process.env,
        ASPNETCORE_ENVIRONMENT: "Production",
        ASPNETCORE_URLS: "http://127.0.0.1:0",
        ConnectionStrings__Default: `Data Source=${join(state, "rankmonkey.db")}`,
    },
    stdio: ["ignore", "pipe", "pipe"],
});
const stopped = once(app, "close");
let logs = "";
let base;

function browser() {
    const cookies = new Map();
    let token;
    return async function request(path, status, form) {
        const response = await fetch(new URL(path, base), {
            method: form ? "POST" : "GET",
            body: form ? new URLSearchParams(Object.entries({ ...form, __RequestVerificationToken: token })
                .flatMap(([key, values]) => [].concat(values).map(value => [key, value]))) : undefined,
            headers: { Cookie: [...cookies.values()].join("; ") },
            redirect: "manual",
            signal: AbortSignal.timeout(5000),
        });
        for (const value of response.headers.getSetCookie()) {
            const pair = value.split(";")[0];
            cookies.set(pair.split("=")[0], pair);
        }
        const html = await response.text();
        token = html.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1] ?? token;
        assert.equal(response.status, status, `${path}: expected HTTP ${status}`);
        return { html, location: response.headers.get("location") };
    };
}

try {
    app.stdout.on("data", chunk => { logs += chunk; });
    app.stderr.on("data", chunk => { logs += chunk; });
    for (let attempt = 0; attempt < 100 && app.exitCode === null; attempt++) {
        base = logs.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1];
        if (base) break;
        await new Promise(done => setTimeout(done, 200));
    }
    assert.ok(base, "RankMonkey started on a loopback port");

    const owner = browser();
    const applicant = browser();
    const other = browser();
    const newGroup = await owner("/new", 200);
    assert.match(newGroup.html, /Weekend Book Club/);
    assert.match(newGroup.html, /Books read this month/);
    assert.doesNotMatch(newGroup.html, /yearsvegan|Vegan life/);
    const created = await owner("/new", 302, {
        Name: "Approval smoke group",
        RequiresJoinApproval: "true",
        Listed: "true",
        CustomName: "Books read",
    });
    const stat = created.location.split("?")[0];
    const group = stat.split("/s/")[0];
    const joinPage = `${group}/join`;

    assert.match((await owner(stat, 200)).html, /name="value"/);
    await owner(`${stat}?handler=Answer`, 302, { nickname: "Admin", value: "10" });
    assert.match((await applicant("/discover?q=Approval", 200)).html, /Request to join/);
    const join = await applicant(joinPage, 200);
    assert.match(join.html, /Request to join/);
    assert.equal((await applicant(stat, 302)).location, joinPage);
    assert.equal((await applicant(`${stat}?handler=Answer`, 302, { nickname: "Pending", value: "9" })).location, joinPage);
    await applicant(joinPage, 302, { nickname: "Pending" });
    assert.match((await applicant(joinPage, 200)).html, /Request sent/);
    assert.match((await applicant(joinPage, 200, { nickname: "Duplicate" })).html, /Request sent/);

    const pending = (await owner(group, 200)).html;
    assert.match(pending, /1 member ·/);
    assert.doesNotMatch(pending, /Duplicate/);
    const requestId = pending.match(/name="requestId" value="(\d+)"/)?.[1];
    assert.ok(requestId);
    const exposed = (await applicant(group, 200)).html;
    assert.match(exposed, /waiting for approval/);
    assert.doesNotMatch(exposed, /name="requestId"/);
    await applicant(`${group}?handler=ReviewJoin`, 403, { requestId, approve: "true" });
    await applicant(`${group}?handler=SetJoinPolicy`, 403, { requiresApproval: "false" });
    await owner(`${group}?handler=ReviewJoin`, 302, { requestId, approve: "true" });
    assert.match((await applicant(stat, 200)).html, /Answering as <strong>Pending<\/strong>/);
    await applicant(`${stat}?handler=Answer`, 302, { value: "9" });
    assert.match((await owner(group, 200)).html, /2 members ·/);

    await other(joinPage, 200);
    await other(joinPage, 302, { nickname: "Declined" });
    const review = await owner(group, 200);
    const nextId = review.html.match(/name="requestId" value="(\d+)"/)?.[1];
    assert.ok(nextId);
    await owner(`${group}?handler=ReviewJoin`, 302, { requestId: nextId, approve: "false" });
    assert.equal((await other(stat, 302)).location, joinPage);
    assert.match((await other(joinPage, 200)).html, /Request to join/);
    await other(joinPage, 302, { nickname: "Now joining" });
    await owner(`${group}?handler=SetJoinPolicy`, 302, { requiresApproval: "false" });
    await other(stat, 200);
    await other(`${stat}?handler=Answer`, 302, { nickname: "Now joining", value: "8" });
    const openGroup = await owner(group, 200);
    assert.match(openGroup.html, /3 members ·/);
    assert.doesNotMatch(openGroup.html, /name="requestId"/);

    const openApplicant = browser();
    await openApplicant(joinPage, 200);
    assert.equal((await openApplicant(joinPage, 302, { nickname: "Joined directly" })).location, group);
    await owner(`${group}?handler=SetJoinPolicy`, 302, { requiresApproval: "true" });
    assert.match((await openApplicant(stat, 200)).html, /Answering as <strong>Joined directly<\/strong>/);
    assert.match((await owner(group, 200)).html, /4 members ·/);
    console.log("Join approval smoke test passed.");

    const olderGroup = await owner("/new", 302, { Name: "Older template group", Keys: "yearsvegan" });
    const olderSlug = olderGroup.location.split("/")[2];
    const copied = await owner(`/new?from=${olderSlug}`, 200);
    assert.match(copied.html, /Years vegan/);
    assert.match(copied.html, /value="yearsvegan"\s+checked/);
    console.log("Public suggestions and existing stat templates smoke test passed.");

    const athlete = browser();
    const challenges = {};
    for (const name of ["Source Gym", "Evening Gym", "Weekend Gym", "Lunch Gym", "Other Gym"]) {
        const created = await owner("/new", 302, { Name: name, Keys: "pushups" });
        challenges[name] = created.location.split("?")[0];
        if (name === "Other Gym") continue;

        const join = challenges[name].split("/s/")[0] + "/join";
        await athlete(join, 200);
        await athlete(join, 302, { nickname: "Athlete" });
    }
    const [source, evening, weekend, lunch, outside] = Object.values(challenges);
    const statId = path => path.split("/").at(-1);
    const selected = [statId(evening), statId(weekend)];
    await athlete(evening, 200);
    await athlete(`${evening}?handler=Answer`, 302, { value: "15" });
    const answerForm = await athlete(source, 200);
    assert.match(answerForm.html, /Also save in these groups/);
    assert.match(answerForm.html, /Evening Gym/);
    assert.match(answerForm.html, /Lunch Gym/);
    assert.doesNotMatch(answerForm.html, /Other Gym/);
    assert.doesNotMatch(answerForm.html, /name="AlsoUpdate"[^>]*checked/);

    const confirmation = await athlete(`${source}?handler=Answer`, 200, { value: "125", AlsoUpdate: selected });
    assert.match(confirmation.html, /exceptional number/);
    assert.match(confirmation.html, new RegExp(`value="${statId(weekend)}" checked`));
    await athlete(`${source}?handler=Answer`, 302, { value: "35", AlsoUpdate: selected });
    assert.match((await athlete(source, 200)).html, /saved here and in 2 other groups/);
    for (const path of [source, evening, weekend]) {
        assert.match((await athlete(`${path}?edit=true`, 200)).html, /name="value" value="35"/);
    }
    assert.doesNotMatch((await athlete(lunch, 200)).html, /Update your answer/);

    const unavailable = await athlete(`${source}?handler=Answer`, 200, { value: "40", AlsoUpdate: statId(outside) });
    assert.match(unavailable.html, /Some selected groups are no longer available/);
    assert.match((await athlete(`${source}?edit=true`, 200)).html, /name="value" value="35"/);
    console.log("Cross-group answer smoke test passed.");
} catch (error) {
    console.error(logs);
    throw error;
} finally {
    app.kill();
    await stopped;
    await rm(state, { recursive: true, force: true });
}
