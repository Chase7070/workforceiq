# WorkforceIQ

[English](README.md) | **中文**

保险业务系统。房屋、家财和汽车保险，从第一次报价到理赔结案都在这里办，每位员工都能看到自己下一步能做什么。

![高管首页，显示有效保单、未结案件和每月图表](docs/images/home.png)

> 公司、员工、客户、保单、价格和付款都是虚构的。不会真的付钱，也没有连接任何真实系统。

## 解决什么问题

在保险公司，一个理赔案件要经过客服、理赔、经理和财务。很容易弄不清案件在谁手里、谁有权批准、当时为什么这样决定。

WorkforceIQ 把这些放在一处：

- 每个未结案件都写明下一步、由谁做、什么时候到期。
- 审批额度属于个人，由服务器检查，不只是在页面上隐藏按钮。
- 准备付款的人不能放行同一笔付款。
- 重要操作都写进历史记录，程序不会改动旧记录。

## 主要功能

| 部分 | 功能 |
|---|---|
| **承保** | 客户、带价格明细的报价、按个人额度核保、保单、变更、续保和取消 |
| **理赔** | 登记、材料、独立复核、赔付或拒赔、客户对拒赔提出复核、结案 |
| **付款** | 准备、放行、登记结果、对账。失败和结果不明的付款有单独的处理办法 |
| **人员和工作** | 推荐谁来接任务并写明理由、请假替班、按小时算工作量、工作异议、加班 |
| **成本** | 工时、供应商费用、单案成本、部门每月预算 |
| **账务** | 模拟分录、每批由另一个人检查、关闭月份、和理赔记录对账 |
| **报表** | 图表、可以点开看具体记录的数字、下载 CSV |
| **制度帮助** | 案件页写明适用的规则，也可以向另一个项目[制度问答助手](https://github.com/Chase7070/workforceiq-policy-assistant)提问 |

| | |
|---|---|
| ![一笔等待经理决定的赔付](docs/images/decision.png) 经理决定赔付 | ![可以接任务的人和理由](docs/images/suggest.png) 谁能接这个任务，为什么 |
| ![报表数字和前一段时间比较](docs/images/reports.png) 每个数字都写明统计什么 | ![等待发送的模拟分录](docs/images/ledger.png) 模拟账务 |

## 一个案件的完整流程

```mermaid
flowchart TB
    A[登记<br/>客服] --> B[检查材料<br/>理赔员]
    B --> C[提议金额<br/>理赔员]
    B -. 有疑问 .-> R[独立复核<br/>理赔经理]
    R -. 解除 .-> B
    C --> D[决定<br/>额度足够的人]
    D --> E[准备付款<br/>财务专员]
    E --> F[放行付款<br/>财务经理]
    F --> G[登记结果并对账<br/>财务]
    G --> H[通知客户并结案<br/>理赔员]
```

按赔付总额决定谁能批：

| 赔付总额 | 最低要哪一级批准 |
|---|---|
| 不超过 NZ$5,000 | 理赔员 |
| 不超过 NZ$25,000 | 理赔经理 |
| 不超过 NZ$100,000 | 理赔负责人 |
| 超过 NZ$100,000 | 高管 |

批准的人还要有足够的书面个人额度。批准总额超过 NZ$20,000 时，付款必须由财务负责人放行。

## 怎样搭建的

```mermaid
flowchart LR
    U[浏览器] --> W[Next.js 网页<br/>端口 3100]
    W -->|/api| S[.NET 后端<br/>端口 5100]
    S --> P[(PostgreSQL)]
    S -. 可选 .-> Q[制度问答助手<br/>端口 8765]
    Q --> M[Qwen 模型<br/>在同一台电脑上]
```

| 部分 | 技术 |
|---|---|
| 网页 | Next.js 16、React 19、TypeScript、普通 CSS |
| 后端 | .NET 10 minimal API、Entity Framework Core、ASP.NET Core Identity |
| 数据库 | PostgreSQL 16 |
| 测试 | xUnit（用真实的 PostgreSQL）、Playwright（用 Chrome） |

几个值得看的做法：

- **任务跟着案件走。** 任务由案件状态产生，不做事就不能勾掉任务。见 [`Desk.cs`](backend/src/WorkforceIQ.Api/Desk.cs)。
- **金额规则是普通代码。** 金额和权限从不由 AI 模型决定。见 [`Rules.cs`](backend/src/WorkforceIQ.Api/Rules.cs)。
- **两个人可以同时操作。** 用行锁和唯一的请求编号，防止重复批准和重复付款。
- **演示数据是“用”出来的。** 程序按日期扮演每位员工，走同样的规则。见 [`DemoHistory.cs`](backend/src/WorkforceIQ.Api/DemoHistory.cs)。

## 怎样运行

启动脚本是为 macOS 写的，只在 Apple 芯片的 Mac 上用过。

**1. 安装工具。** 需要 PostgreSQL 16、.NET 10 SDK 和 Node.js（开发时用的是 23.11）。用 [Homebrew](https://brew.sh) 安装 PostgreSQL：

```bash
brew install postgresql@16
brew services start postgresql@16
export PATH="/opt/homebrew/opt/postgresql@16/bin:$PATH"
```

另外两个从 [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [nodejs.org](https://nodejs.org) 下载。

**2. 启动 WorkforceIQ。** 在这个仓库的文件夹里运行：

```bash
./scripts/start.sh
```

第一次会下载程序包，新建数据库 `workforceiq_demo`，并放入两年的虚构业务。终端提示后，打开 <http://localhost:3100>。按 Control-C 停止。

**3. 登录。** 在登录页点一个名字。所有人的密码都是 `harbour-kowhai-demo`。

| 人员 | 岗位 | 适合看什么 |
|---|---|---|
| Mia Carter | 客服 | 新客户、报价和报案 |
| Liam Walker | 理赔员 | 材料和赔付提议 |
| Grace Wilson | 理赔经理 | 做决定、把工作交给别人 |
| Helen Moore | 理赔负责人 | 团队页和较大的案件 |
| Priya Shah | 核保员 | 需要人工决定的报价 |
| Noah Bennett | 财务专员 | 准备付款和分录 |
| Ruby Evans | 财务经理 | 放行付款和分录 |
| David Clark | 高管 | 图表和最大的案件 |

**4. 可选：制度提问。** 在[制度问答助手](https://github.com/Chase7070/workforceiq-policy-assistant)自己的文件夹里启动它。没有它，其他功能照常使用。

### Docker

`compose.yaml` 和两个 Dockerfile 已经写好，但**从来没有构建或运行过**。现在请用上面的步骤。

## 测试

测试需要一个单独的空数据库和 Google Chrome。测试会清空 `workforceiq_test`，不会碰演示数据。

```bash
createdb workforceiq_test
(cd backend && dotnet test)
```

```bash
dropdb workforceiq_test && createdb workforceiq_test
(cd web && npm ci)
(cd e2e && npm ci && npx playwright test)
```

两组要先后运行，因为用的是同一个数据库。

2026 年 12 月 28 日，152 项后端测试和 22 项浏览器测试全部通过。OpenAI Codex 另外测了 13 轮，其中一轮没写完报告就停了。第一轮找到 12 个问题，其中 4 个严重，例如付款结果还不明，案件却能结案。发现的问题都已修改，大部分修改又复查过。[测试报告](reports)是中文的。

## 已知不足

- 价格、核保规则和人工费率都是虚构的，没有保险专家看过。
- 材料只能标记为已收到，不能上传文件，也不会真的给客户发消息。
- 不收保费，已结案的案件不能重新打开。
- 制度问答助手看不到案件内容，答案也可能有错。
- Forecasts 是占位页，还没有机器学习。
- 只在一台电脑上运行过，没有部署。演示密码不能用在真实环境。

## 下一步

1. 构建并测试 Docker。
2. 增加审批额度到期提醒，以及员工调岗或离职时的工作交接。
3. 用演示数据试做第一个预测，例如一个案件要多久才能结案。

[详细说明](docs/GUIDE_ZH.md)里有各岗位的操作步骤、43 条设计决定和完整的未完成清单。

## 怎样使用 AI

这是个人项目。我定目标和范围，并做产品决定。Claude 按我的要求写了大部分代码和自动测试。Codex 单独测试，没有改代码。
