# IconForge Telemetry Worker (Cloudflare Workers + D1)

免费、零服务器运维的匿名使用统计后端，每天自带 **10 万次免费请求**，包含内置赛博科技风可视化统计看板。

## 3 分钟部署步骤

1. 登录 Cloudflare（首次需要浏览器授权）：
   ```bash
   cd telemetry-worker
   npx wrangler login
   ```

2. 创建免费的 D1 数据库，并把终端输出的 `database_id` 填入 `wrangler.toml`：
   ```bash
   npx wrangler d1 create iconforge-stats
   ```

3. 初始化数据库表结构并部署 Worker：
   ```bash
   npx wrangler d1 execute iconforge-stats --remote --file=schema.sql
   npx wrangler deploy
   ```

4. （可选）给统计看板加访问密码：
   ```bash
   npx wrangler secret put ADMIN_TOKEN
   ```
   设置后访问看板地址为：`https://你的worker域名/?token=你的密码`（`/api/ping` 客户端上报接口不受密码影响）。

5. 将部署成功后获得的 Worker 地址（如 `https://iconforge-telemetry.你的子域.workers.dev`）填入：
   - 源码 `src/IconForge.App/Core/TelemetryService.cs` 中的 `DefaultEndpoint`（重新编译后发给用户即自动生效）；
   - 或直接在 IconForge 客户端「引擎与集成」面板中粘贴并点击「保存并测试」。
