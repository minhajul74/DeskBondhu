// Gives the two PCs of an accepted request a short-lived relay (TURN) password.
// Secrets: CF_TURN_KEY_ID, CF_TURN_KEY_SECRET, CF_ACCOUNT_ID and CF_ANALYTICS_TOKEN.

// 1,000 GB a month are free. The rest is room for sessions that are already running.
const monthlyLimitBytes = 800e9;

const reply = (status: number, body: unknown) =>
  Response.json(body, { status, headers: { "Cache-Control": "no-store" } });

// Calls a database function as the signed-in user, so the database checks who is asking.
async function rows(name: string, requestId: string, authorization: string): Promise<{ status?: string; seconds_left?: number }[]> {
  const keys = JSON.parse(Deno.env.get("SUPABASE_PUBLISHABLE_KEYS") ?? "{}");
  const response = await fetch(`${Deno.env.get("SUPABASE_URL")}/rest/v1/rpc/${name}`, {
    method: "POST",
    headers: {
      Authorization: authorization,
      apikey: keys.default ?? Deno.env.get("SUPABASE_ANON_KEY") ?? "",
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ p_request_id: requestId }),
  });
  if (!response.ok) {
    await response.body?.cancel();
    return [];
  }
  return await response.json();
}

// Returns null when Cloudflare does not give a number.
async function bytesThisMonth(): Promise<number | null> {
  const query = `query ($account: string!, $from: Date!) {
    viewer { accounts(filter: { accountTag: $account }) {
      callsTurnUsageAdaptiveGroups(limit: 1, filter: { date_geq: $from }) { sum { egressBytes } }
    } }
  }`;
  const variables = {
    account: Deno.env.get("CF_ACCOUNT_ID")?.trim(),
    from: new Date().toISOString().slice(0, 8) + "01",
  };
  try {
    const response = await fetch("https://api.cloudflare.com/client/v4/graphql", {
      method: "POST",
      headers: {
        Authorization: `Bearer ${Deno.env.get("CF_ANALYTICS_TOKEN")?.trim()}`,
        "Content-Type": "application/json",
      },
      body: JSON.stringify({ query, variables }),
    });
    const { data, errors } = await response.json();
    const usage = data?.viewer?.accounts?.[0]?.callsTurnUsageAdaptiveGroups;
    if (!response.ok || errors?.length || !Array.isArray(usage)) {
      console.error(`Usage query answered ${response.status}`, errors?.[0]?.message ?? "");
      return null;
    }
    return usage[0]?.sum?.egressBytes ?? 0;
  } catch {
    console.error("The usage query failed");
    return null;
  }
}

Deno.serve(async (request) => {
  if (request.method !== "POST") return reply(405, { error: "Use POST" });

  const authorization = request.headers.get("Authorization") ?? "";
  const body = await request.json().catch(() => null);
  const requestId = body?.request_id;
  if (!authorization.startsWith("Bearer ") || typeof requestId !== "string" || !/^[0-9a-f-]{36}$/i.test(requestId)) {
    return reply(400, { error: "Invalid request" });
  }

  // The PC that sent the request asks first. The other PC can ask once connection details exist.
  const [sent] = await rows("get_sent_request", requestId, authorization);
  const allowed = sent
    ? sent.status === "accepted"
    : (await rows("get_session_details", requestId, authorization)).length > 0;
  if (!allowed) return reply(403, { error: "No open session" });

  const keyId = Deno.env.get("CF_TURN_KEY_ID")?.trim();
  const keySecret = Deno.env.get("CF_TURN_KEY_SECRET")?.trim();
  if (!keyId || !keySecret) return reply(503, { error: "No relay is set up" });

  // The relay password expires when the controlling user's time for today is used up.
  const [time] = await rows("get_relay_seconds", requestId, authorization);
  if (!time?.seconds_left) return reply(429, { error: "Today's time is used up" });

  const used = await bytesThisMonth();
  if (used === null) return reply(503, { error: "The relay usage is not known" });
  // Not an error status, because the app shows a message for this case.
  if (used >= monthlyLimitBytes) return reply(200, { iceServers: [], limit_reached: true });

  const response = await fetch(
    `https://rtc.live.cloudflare.com/v1/turn/keys/${encodeURIComponent(keyId)}/credentials/generate-ice-servers`,
    {
      method: "POST",
      headers: { Authorization: `Bearer ${keySecret}`, "Content-Type": "application/json" },
      body: JSON.stringify({ ttl: Math.max(60, time.seconds_left) }),
    },
  );
  if (!response.ok) {
    console.error(`Relay service answered ${response.status}`);
    await response.body?.cancel();
    return reply(502, { error: "The relay service refused" });
  }
  const { iceServers } = await response.json();
  return reply(200, { iceServers });
});
