<#
.SYNOPSIS
    重建测试库 WmsDb_Test（DROP -> CREATE -> 依次执行 docs/sql/01~10）。

.DESCRIPTION
    只服务一个目的：给 Wms.Api.Tests 提供一张可随时重建的干净库。
    它【绝不会】碰开发库 WmsDb —— 库名在脚本里硬编码为 WmsDb_Test，
    并且下面有显式校验，改错一个字母就 throw 退出。

    为什么不用 sqlcmd？
    本机 sqlcmd 的资源文件损坏（rll 加载失败），上一轮已验证不可用；
    这里用 System.Data.SqlClient 逐 batch 执行，效果等价。

    为什么还要处理 :setvar？
    docs/sql/*.sql 首行是 sqlcmd 指令（给手工执行时提供默认库名 WmsDb）。
    SqlClient 不认这种指令，所以执行前把以 ":" 开头的行丢掉，
    再自己替换 $(DbName) 占位符。

    幂等：可以反复执行，每次都得到同一个空库 + 种子数据。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\create-test-db.ps1
#>

[CmdletBinding()]
param(
    # 只允许改实例名，不允许改库名
    [string]$ServerInstance = '.',

    # 脚本目录，默认仓库下的 docs/sql。
    # 不能在 param 默认值里用 $PSScriptRoot：PS 5.1 在 -File 调用时，
    # param 求值阶段该变量还是空字符串，Join-Path 会直接报错。下面补默认值。
    [string]$SqlRoot = ''
)

if (-not $SqlRoot) {
    $SqlRoot = Join-Path $PSScriptRoot '..\docs\sql'
}

$ErrorActionPreference = 'Stop'

# ── 硬校验：库名必须是 WmsDb_Test ─────────────────────────────────────
# 这不是可配置参数，是常量。校验的目的是防止将来有人"顺手"把它改成 WmsDb
# 然后跑一次，把开发库连数据一起清掉。
$DbName = 'WmsDb_Test'

if ($DbName -cne 'WmsDb_Test') {
    throw "拒绝执行：目标库名 '$DbName' 不等于 'WmsDb_Test'。本脚本只允许操作测试库。"
}

if ($DbName -eq 'WmsDb') {
    throw "拒绝执行：目标库名是开发库 WmsDb。"
}

if ($DbName -notmatch '^[A-Za-z0-9_]+$') {
    throw "拒绝执行：目标库名 '$DbName' 含非法字符（只允许字母、数字、下划线）。"
}

# 42 = 01~07 建好的 41 张 + 08 新增的 WriteIdempotency。
# 这个数字必须与 docs/sql 的执行清单同步：少跑一个脚本，库就缺列/缺表，
# API 测试会以"列名无效"的数据库错误失败，而不是给出"测试库没建全"的明确提示。
$expectedTables = 42
$expectedViews = 3

$masterConnectionString = "Server=$ServerInstance;Database=master;Integrated Security=SSPI;TrustServerCertificate=True"
$testConnectionString = "Server=$ServerInstance;Database=$DbName;Integrated Security=SSPI;TrustServerCertificate=True"

function New-Connection([string]$connectionString) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $connectionString
    $connection.Open()
    return $connection
}

function Invoke-Batch($connection, [string]$sql, [string]$label) {
    $command = $connection.CreateCommand()
    $command.CommandText = $sql
    $command.CommandTimeout = 120

    try {
        $null = $command.ExecuteNonQuery()
    }
    catch {
        throw "[$label] 执行失败：$($_.Exception.Message)"
    }
}

<#
    执行一个 SQL 文件：
    1. 按 "独占一行的 GO" 切 batch
    2. 丢掉 sqlcmd 指令行（以 ":" 开头）
    3. 把 $(DbName) 换成目标库名
    4. 逐个 batch 执行
#>
function Invoke-SqlFile($connection, [string]$path, [string]$dbName) {
    if (-not (Test-Path $path)) {
        throw "脚本不存在：$path"
    }

    $raw = Get-Content $path -Raw -Encoding UTF8

    # (?im) 忽略大小写 + 多行：只认"整行只有 GO"的写法，避免误切含 GO 的字符串
    $batches = [regex]::Split($raw, '(?im)^\s*GO\s*$')

    $executed = 0
    foreach ($batch in $batches) {
        if ([string]::IsNullOrWhiteSpace($batch)) { continue }

        # 去掉 sqlcmd 指令行（:setvar / :on error / :r 等）
        $lines = $batch -split "`r?`n" | Where-Object { $_ -notmatch '^\s*:' }
        $sql = ($lines -join "`r`n").Trim()

        if ([string]::IsNullOrWhiteSpace($sql)) { continue }

        $sql = $sql.Replace('$(DbName)', $dbName)

        # 剩下未知占位符说明有人加了新变量但没在这里替换 —— 直接失败，别静默执行
        if ($sql -match '\$\((\w+)\)') {
            throw "[$path] 存在未替换的占位符：$($Matches[0])"
        }

        Invoke-Batch $connection $sql (Split-Path $path -Leaf)
        $executed++
    }

    Write-Host ("  {0,-24} {1,3} batches" -f (Split-Path $path -Leaf), $executed)
}

Write-Host "=== create-test-db ==="
Write-Host "server : $ServerInstance"
Write-Host "target : $DbName  (开发库 WmsDb 不会被触碰)"

# ── 1. 若存在则删除 ────────────────────────────────────────────────
$master = New-Connection $masterConnectionString

try {
    $check = $master.CreateCommand()
    $check.CommandText = "SELECT DB_ID(N'$DbName')"
    $exists = $check.ExecuteScalar()

    # ExecuteScalar 在库里没有这个库时返回 DBNull.Value（不是 $null）。
    # 旧写法 `$exists -ne [System.DBNull]` 拿"值"跟"类型"比较，永远不相等，
    # 于是库不存在也会走进"已存在"分支，ALTER DATABASE 直接报错。用 -is 判断。
    if ($null -ne $exists -and $exists -isnot [System.DBNull]) {
        Write-Host "[1/3] 已存在，先删除 ..."
        Invoke-Batch $master "ALTER DATABASE [$DbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;" 'drop-prepare'
        Invoke-Batch $master "DROP DATABASE [$DbName];" 'drop'
    }
    else {
        Write-Host "[1/3] 不存在，跳过删除"
    }

    # ── 2. 建库 ────────────────────────────────────────────────────
    # 说明：01-master.sql 自己也会 DROP + CREATE（它是 DDL 的唯一权威）。
    # 这里先建一次是为了"库不存在时也能定位问题"，不会与 01 冲突 —— 01 会重建。
    Write-Host "[2/3] 创建空库 ..."
    Invoke-Batch $master "CREATE DATABASE [$DbName];" 'create'
}
finally {
    $master.Close()
}

# ── 3. 依次执行 01~10 ──────────────────────────────────────────────
# 只跑 01~07 会得到一个"看起来建成了"但缺 08 增量列、缺 09 权限点、
# 缺 10 员工绑定的库：表数量对不上倒是能发现，真正的问题是测试会以业务失败的形式暴露，
# 排查成本远高于在这里补齐脚本。
Write-Host "[3/3] 执行建库脚本 01~10 ..."

$scripts = @(
    '01-master.sql',
    '02-inventory.sql',
    '03-inbound.sql',
    '04-outbound.sql',
    '05-stocktaking.sql',
    '06-seed.sql',
    '07-report-views.sql',
    '08-remediation.sql',
    '09-permissions.sql',
    '10-bind-employee.sql'
)

$connection = New-Connection $masterConnectionString
try {
    foreach ($script in $scripts) {
        Invoke-SqlFile $connection (Join-Path $SqlRoot $script) $DbName
    }
}
finally {
    $connection.Close()
}

# ── 4. 核对结果 ───────────────────────────────────────────────────
$verify = New-Connection $testConnectionString
try {
    $q = $verify.CreateCommand()
    $q.CommandText = 'SELECT (SELECT COUNT(*) FROM sys.tables), (SELECT COUNT(*) FROM sys.views)'
    $reader = $q.ExecuteReader()
    $null = $reader.Read()
    $tableCount = [int]$reader.GetValue(0)
    $viewCount = [int]$reader.GetValue(1)
    $reader.Close()
}
finally {
    $verify.Close()
}

Write-Host ""
Write-Host ("表：{0} / 期望 {1}" -f $tableCount, $expectedTables)
Write-Host ("视图：{0} / 期望 {1}" -f $viewCount, $expectedViews)

if ($tableCount -ne $expectedTables -or $viewCount -ne $expectedViews) {
    throw "测试库不完整：表 $tableCount（期望 $expectedTables），视图 $viewCount（期望 $expectedViews）。请检查上面的 batch 是否有失败。"
}

Write-Host "=== TEST DB READY: $DbName ==="
Write-Host "下一步：dotnet test tests\Wms.Api.Tests（工厂会自动连 $DbName）"
