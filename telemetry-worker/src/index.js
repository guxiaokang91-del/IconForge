const CORS_HEADERS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type, Authorization",
};

function getBeijingDay(date = new Date()) {
  const utc8 = new Date(date.getTime() + 8 * 60 * 60 * 1000);
  return utc8.toISOString().slice(0, 10);
}

function getBeijingDayOffset(offsetDays) {
  const d = new Date(Date.now() + offsetDays * 86400000);
  return getBeijingDay(d);
}

function jsonResponse(data, status = 200) {
  return new Response(JSON.stringify(data), {
    status,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      ...CORS_HEADERS,
    },
  });
}

function isAuthorized(request, env) {
  if (!env.ADMIN_TOKEN) return true;
  const url = new URL(request.url);
  const tokenParam = url.searchParams.get("token");
  const authHeader = request.headers.get("Authorization")?.replace(/^Bearer\s+/i, "");
  return tokenParam === env.ADMIN_TOKEN || authHeader === env.ADMIN_TOKEN;
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url);
    const path = url.pathname;

    // 1. Telemetry Ping Endpoint (POST /api/ping)
    if (path === "/api/ping" && request.method === "POST") {
      try {
        const body = await request.json();
        const uid = String(body?.uid || "").trim().slice(0, 64);
        const appVersion = String(body?.version || "unknown").trim().slice(0, 32);
        const osVersion = String(body?.os || "Windows").trim().slice(0, 64);
        const country = String(request.cf?.country || "UN").slice(0, 8);

        if (!uid || uid.length < 8) {
          return jsonResponse({ ok: false, error: "invalid_uid" }, 400);
        }

        const nowIso = new Date().toISOString();
        const today = getBeijingDay();

        await env.DB.batch([
          env.DB.prepare(
            `INSERT INTO devices (uid, first_seen, last_seen, launches, app_version, os_version, country)
             VALUES (?1, ?2, ?2, 1, ?3, ?4, ?5)
             ON CONFLICT(uid) DO UPDATE SET
               last_seen = excluded.last_seen,
               launches = devices.launches + 1,
               app_version = excluded.app_version,
               os_version = excluded.os_version,
               country = excluded.country`
          ).bind(uid, nowIso, appVersion, osVersion, country),
          env.DB.prepare(
            `INSERT INTO daily_active (day, uid, launches)
             VALUES (?1, ?2, 1)
             ON CONFLICT(day, uid) DO UPDATE SET
               launches = daily_active.launches + 1`
          ).bind(today, uid),
        ]);

        return jsonResponse({
          ok: true,
          latest_version: env.LATEST_VERSION || "1.2.0",
          day: today,
        });
      } catch (err) {
        return jsonResponse({ ok: false, error: "bad_request" }, 400);
      }
    }

    // 2. Stats JSON Endpoint (GET /api/stats)
    if (path === "/api/stats" && request.method === "GET") {
      if (!isAuthorized(request, env)) {
        return jsonResponse({ ok: false, error: "unauthorized" }, 401);
      }

      const today = getBeijingDay();
      const day7 = getBeijingDayOffset(-6);
      const day30 = getBeijingDayOffset(-29);
      const day14 = getBeijingDayOffset(-13);

      const [totals, todayRow, wauRow, mauRow, trendRows, versionRows, countryRows] =
        await Promise.all([
          env.DB.prepare(
            `SELECT COUNT(*) AS total_users, COALESCE(SUM(launches), 0) AS total_launches FROM devices`
          ).first(),
          env.DB.prepare(
            `SELECT COUNT(*) AS dau, COALESCE(SUM(launches), 0) AS launches FROM daily_active WHERE day = ?1`
          )
            .bind(today)
            .first(),
          env.DB.prepare(
            `SELECT COUNT(DISTINCT uid) AS wau FROM daily_active WHERE day >= ?1`
          )
            .bind(day7)
            .first(),
          env.DB.prepare(
            `SELECT COUNT(DISTINCT uid) AS mau FROM daily_active WHERE day >= ?1`
          )
            .bind(day30)
            .first(),
          env.DB.prepare(
            `SELECT day, COUNT(*) AS dau, SUM(launches) AS launches
             FROM daily_active
             WHERE day >= ?1
             GROUP BY day
             ORDER BY day ASC`
          )
            .bind(day14)
            .all(),
          env.DB.prepare(
            `SELECT app_version AS version, COUNT(*) AS users
             FROM devices
             GROUP BY app_version
             ORDER BY users DESC
             LIMIT 10`
          ).all(),
          env.DB.prepare(
            `SELECT country, COUNT(*) AS users
             FROM devices
             GROUP BY country
             ORDER BY users DESC
             LIMIT 10`
          ).all(),
        ]);

      return jsonResponse({
        ok: true,
        today,
        latestVersion: env.LATEST_VERSION || "1.2.0",
        totalUsers: totals?.total_users || 0,
        totalLaunches: totals?.total_launches || 0,
        todayActive: todayRow?.dau || 0,
        todayLaunches: todayRow?.launches || 0,
        last7DaysActive: wauRow?.wau || 0,
        last30DaysActive: mauRow?.mau || 0,
        dailyTrend: trendRows?.results || [],
        versions: versionRows?.results || [],
        countries: countryRows?.results || [],
      });
    }

    // 3. Built-in Cyber-Tech HTML Dashboard (GET / or /dashboard)
    if ((path === "/" || path === "/dashboard") && request.method === "GET") {
      if (!isAuthorized(request, env)) {
        return new Response("Unauthorized: append ?token=YOUR_ADMIN_TOKEN", { status: 401 });
      }
      const token = url.searchParams.get("token") || "";
      return new Response(renderDashboardHtml(token), {
        headers: { "Content-Type": "text/html; charset=utf-8" },
      });
    }

    return new Response("Not Found", { status: 404 });
  },
};

function renderDashboardHtml(token) {
  const statsUrl = token ? `/api/stats?token=${encodeURIComponent(token)}` : "/api/stats";
  return `<!DOCTYPE html>
<html lang="zh-CN">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>IconForge // 实时使用统计看板</title>
  <style>
    :root {
      --bg: #060a13;
      --card: rgba(14, 23, 43, 0.85);
      --border: rgba(0, 240, 255, 0.22);
      --cyan: #00f0ff;
      --violet: #8b5cf6;
      --green: #10b981;
      --text: #f1f5f9;
      --muted: #94a3b8;
    }
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      font-family: "Segoe UI", "Microsoft YaHei UI", system-ui, sans-serif;
      background: radial-gradient(circle at 12% 10%, rgba(0,240,255,0.12), transparent 36%),
                  radial-gradient(circle at 88% 85%, rgba(139,92,246,0.15), transparent 38%),
                  var(--bg);
      color: var(--text);
      min-height: 100vh;
      padding: 28px 20px;
    }
    .wrap { max-width: 1060px; margin: 0 auto; }
    header {
      display: flex; justify-content: space-between; align-items: center;
      margin-bottom: 24px; padding-bottom: 16px; border-bottom: 1px solid #1e2e4d;
    }
    .brand { display: flex; align-items: center; gap: 12px; }
    .logo {
      width: 38px; height: 38px; border-radius: 10px;
      border: 1.5px solid var(--cyan); background: #10203d;
      display: grid; place-items: center; color: var(--cyan); font-size: 18px;
      box-shadow: 0 0 18px rgba(0,240,255,0.35);
    }
    h1 { font-size: 19px; letter-spacing: 0.6px; }
    .sub { font-size: 12px; color: var(--muted); margin-top: 2px; }
    .btn {
      background: linear-gradient(135deg, #00d4ff, #3b82f6, #8b5cf6);
      color: #040812; font-weight: 700; border: none; border-radius: 9px;
      padding: 9px 16px; cursor: pointer; font-size: 13px;
    }
    .kpis {
      display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr));
      gap: 14px; margin-bottom: 18px;
    }
    .card {
      background: var(--card); border: 1px solid var(--border);
      border-radius: 14px; padding: 18px; backdrop-filter: blur(8px);
    }
    .kpi-label { font-size: 11px; color: var(--muted); text-transform: uppercase; letter-spacing: 0.8px; }
    .kpi-val { font-size: 32px; font-weight: 800; margin-top: 8px; color: var(--cyan); }
    .kpi-val.violet { color: #c4b5fd; }
    .kpi-val.green { color: #34d399; }
    .grid-2 { display: grid; grid-template-columns: 1.5fr 1fr; gap: 14px; }
    @media (max-width: 780px) { .grid-2 { grid-template-columns: 1fr; } }
    .card h2 { font-size: 13px; color: var(--cyan); margin-bottom: 14px; letter-spacing: 0.5px; }
    .bars { display: flex; align-items: flex-end; gap: 8px; height: 180px; padding-top: 12px; }
    .bar-col { flex: 1; display: flex; flex-direction: column; align-items: center; gap: 6px; height: 100%; justify-content: flex-end; }
    .bar {
      width: 100%; max-width: 32px; min-height: 4px; border-radius: 6px 6px 2px 2px;
      background: linear-gradient(180deg, #00f0ff, #3b82f6);
      box-shadow: 0 0 12px rgba(0,240,255,0.28);
    }
    .bar-num { font-size: 11px; color: var(--text); font-weight: 600; }
    .bar-day { font-size: 10px; color: var(--muted); }
    .list { display: flex; flex-direction: column; gap: 9px; }
    .row { display: flex; justify-content: space-between; font-size: 13px; padding: 7px 10px; background: #0a1224; border-radius: 8px; border: 1px solid #1b2b4a; }
    .badge { color: var(--cyan); font-weight: 700; }
    footer { margin-top: 22px; text-align: center; font-size: 12px; color: var(--muted); }
    footer a { color: var(--cyan); text-decoration: none; }
  </style>
</head>
<body>
  <div class="wrap">
    <header>
      <div class="brand">
        <div class="logo">◈</div>
        <div>
          <h1>ICONFORGE // TELEMETRY HUD</h1>
          <div class="sub">Cloudflare Workers + D1 匿名使用统计看板</div>
        </div>
      </div>
      <button class="btn" onclick="loadStats()">刷新数据</button>
    </header>

    <div class="kpis">
      <div class="card"><div class="kpi-label">累计独立设备 (总人数)</div><div class="kpi-val" id="totalUsers">--</div></div>
      <div class="card"><div class="kpi-label">今日活跃设备 (DAU)</div><div class="kpi-val green" id="todayActive">--</div></div>
      <div class="card"><div class="kpi-label">近 7 日活跃 (WAU)</div><div class="kpi-val violet" id="wau">--</div></div>
      <div class="card"><div class="kpi-label">累计启动次数</div><div class="kpi-val" id="totalLaunches">--</div></div>
    </div>

    <div class="grid-2">
      <div class="card">
        <h2>近 14 天活跃趋势 (DAU)</h2>
        <div class="bars" id="trendBars"></div>
      </div>
      <div class="card">
        <h2>版本与地区分布</h2>
        <div class="list" id="versionList"></div>
        <h2 style="margin-top:16px">地区 TOP</h2>
        <div class="list" id="countryList"></div>
      </div>
    </div>

    <footer>
      IconForge Official · <a href="https://www.srzxkj.com" target="_blank">www.srzxkj.com</a>
    </footer>
  </div>

  <script>
    async function loadStats() {
      const res = await fetch(${JSON.stringify(statsUrl)});
      const data = await res.json();
      if (!data.ok) return;

      document.getElementById("totalUsers").textContent = data.totalUsers;
      document.getElementById("todayActive").textContent = data.todayActive;
      document.getElementById("wau").textContent = data.last7DaysActive;
      document.getElementById("totalLaunches").textContent = data.totalLaunches;

      const bars = document.getElementById("trendBars");
      bars.innerHTML = "";
      const trend = data.dailyTrend || [];
      const maxDau = Math.max(1, ...trend.map(x => x.dau));
      if (trend.length === 0) {
        bars.innerHTML = '<div style="color:#64748b;font-size:13px;margin:auto">暂无活跃记录</div>';
      } else {
        for (const item of trend) {
          const h = Math.max(8, Math.round((item.dau / maxDau) * 130));
          const col = document.createElement("div");
          col.className = "bar-col";
          col.innerHTML = \`<div class="bar-num">\${item.dau}</div><div class="bar" style="height:\${h}px" title="\${item.day}: \${item.dau}人 / \${item.launches}次启动"></div><div class="bar-day">\${item.day.slice(5)}</div>\`;
          bars.appendChild(col);
        }
      }

      const vList = document.getElementById("versionList");
      vList.innerHTML = (data.versions || []).map(v => \`<div class="row"><span>v\${v.version}</span><span class="badge">\${v.users} 台</span></div>\`).join("") || '<div class="row"><span>暂无数据</span></div>';

      const cList = document.getElementById("countryList");
      cList.innerHTML = (data.countries || []).map(c => \`<div class="row"><span>\${c.country}</span><span class="badge">\${c.users} 台</span></div>\`).join("") || '<div class="row"><span>暂无数据</span></div>';
    }
    loadStats();
  </script>
</body>
</html>`;
}
