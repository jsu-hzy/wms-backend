<#
.SYNOPSIS
    造一批"生产味"的演示数据（全部走业务接口，不直接写库）。

.DESCRIPTION
    为什么不写 INSERT？
    库存是"标签 + 余额 + 流水"三者联动的，直接插表会立刻破坏
    SUM(流水) == 余额 这条对账基线 —— 演示数据看起来有，一按对账就露馅。
    所以这里全部调 API：收货走点收、上架走移库，产生的数据天然自洽。

    幂等：编码统一 DEMO- 前缀，已存在则跳过，可以反复执行。
    不影响既有用例：只操作 DEMO-MAT-* 物料，不碰 MAT-001 的可用量。

.PARAMETER Materials
    新建演示物料数量（默认 12）。

.PARAMETER Receipts
    收货单数量（默认 9，三种状态各三分之一）。

.PARAMETER Requisitions
    要料单数量（默认 6，三种进度各三分之一）。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\seed-demo-data.ps1
#>

[CmdletBinding()]
param(
    [string]$BaseUrl = 'http://127.0.0.1:5199',
    [string]$UserName = 'admin',
    [string]$Password = 'Admin@12345',
    [int]$Materials = 12,
    [int]$Receipts = 9,
    [int]$Requisitions = 6,
    [int]$Employees = 6
)

$ErrorActionPreference = 'Stop'

function Invoke-Api {
    param(
        [string]$Method,
        [string]$Path,
        $Body,
        [hashtable]$Headers
    )

    $uri = "$BaseUrl$Path"
    $params = @{
        Method      = $Method
        Uri         = $uri
        Headers     = $Headers
        ContentType = 'application/json; charset=utf-8'
        TimeoutSec  = 30
    }

    if ($null -ne $Body) {
        $params['Body'] = ($Body | ConvertTo-Json -Depth 6 -Compress)
    }

    try {
        return Invoke-WebRequest @params -UseBasicParsing
    }
    catch {
        # PS 5.1 里 ErrorDetails 常常是空的，必须自己读响应流，
        # 否则只能看到一个光秃秃的 422，没法判断是哪条业务规则
        $detail = ''
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) {
            $detail = $_.ErrorDetails.Message
        }
        elseif ($_.Exception.Response) {
            $stream = $_.Exception.Response.GetResponseStream()
            if ($stream) {
                $reader = New-Object System.IO.StreamReader($stream)
                $detail = $reader.ReadToEnd()
                $reader.Close()
            }
        }

        throw "$Method $Path 失败：$($_.Exception.Response.StatusCode.value__) $detail"
    }
}

function Get-ApiJson {
    param([string]$Path, [hashtable]$Headers)
    return (Invoke-Api -Method Get -Path $Path -Headers $Headers).Content | ConvertFrom-Json
}

Write-Host "=== seed-demo-data ==="
Write-Host "base : $BaseUrl"

# ── 登录 ──────────────────────────────────────────────
$login = Invoke-Api -Method Post -Path '/api/auth/login' -Body @{
    userName = $UserName
    password = $Password
}

$token = ($login.Content | ConvertFrom-Json).token
if (-not $token) { throw '登录失败：没有拿到 token。' }

$headers = @{ Authorization = "Bearer $token" }
Write-Host 'login: ok'

# ── 基础数据（只要 Id，不新建仓库，避免影响既有用例） ───
$warehouses = Get-ApiJson '/api/master-data/warehouses' $headers
$warehouse = $warehouses | Where-Object { -not $_.isVirtual } | Select-Object -First 1
if (-not $warehouse) { throw '没有实体仓，请先维护主数据。' }

$partners = Get-ApiJson '/api/master-data/partners?partnerType=1' $headers
$supplier = $partners | Select-Object -First 1
if (-not $supplier) { throw '没有供应商，请先维护主数据。' }

$zones = Get-ApiJson '/api/master-data/zones' $headers
$storageZone = $zones | Where-Object { $_.zoneType -eq 2 -and $_.isActive -and $_.warehouseId -eq $warehouse.id } | Select-Object -First 1
if (-not $storageZone) { throw '仓库下没有启用的存储区，无法上架。' }

$locations = Get-ApiJson "/api/master-data/locations?zoneId=$($storageZone.id)" $headers
$putawayLocation = $locations | Select-Object -First 1
if (-not $putawayLocation) { throw '存储区下没有货位。' }

Write-Host "warehouse=$($warehouse.warehouseCode) zone=$($storageZone.zoneCode) location=$($putawayLocation.locationCode)"

$units = @('KG', 'PCS')

# ── 1. 物料 ───────────────────────────────────────────
$existingMats = Get-ApiJson '/api/master-data/materials?take=500' $headers
$createdMaterials = @()
$newMaterialCount = 0

for ($i = 1; $i -le $Materials; $i++) {
    $code = 'DEMO-MAT-{0:D3}' -f $i
    $found = $existingMats | Where-Object { $_.materialCode -eq $code }

    if ($found) {
        $createdMaterials += $found[0]
        continue
    }

    # 管效期必须同时管批次：效期是按批次追溯的，没有批次就没法定位是哪一批过期
    # （这条是实测出来的：只开效期会被 422 拦下）
    $shelfLife = ($i % 3 -eq 0)

    $body = @{
        materialCode       = $code
        materialName       = "演示物料-$('{0:D3}' -f $i)"
        baseUnitCode       = $units[($i - 1) % 2]
        isBatchManaged     = (($i % 2 -eq 0) -or $shelfLife)
        isShelfLifeManaged = $shelfLife
        isInspectionExempt = ($i % 4 -ne 0)   # 每 4 个留一个需检，演示待检库存
        safetyStock        = 20
        specification      = "规格-$i"
        remark             = '演示数据（seed-demo-data）'
    }

    $resp = Invoke-Api -Method Post -Path '/api/master-data/materials' -Body $body -Headers $headers
    $id = ($resp.Content | ConvertFrom-Json).id
    $newMaterialCount++

    $createdMaterials += [pscustomobject]@{ id = $id; materialCode = $code; baseUnitCode = $body.baseUnitCode }
}

Write-Host "materials: 新建 $newMaterialCount / 合计 $($createdMaterials.Count)"

# ── 2. 往来单位 ───────────────────────────────────────
$newPartnerCount = 0
$existingPartners = Get-ApiJson '/api/master-data/partners' $headers

foreach ($spec in @(
    @{ code = 'DEMO-SUP-001'; name = '演示供应商-华东金属'; type = 1 },
    @{ code = 'DEMO-SUP-002'; name = '演示供应商-西南电子'; type = 1 },
    @{ code = 'DEMO-CUS-001'; name = '演示客户-装配一厂'; type = 2 },
    @{ code = 'DEMO-CUS-002'; name = '演示客户-装配二厂'; type = 2 }
)) {
    if ($existingPartners | Where-Object { $_.partnerCode -eq $spec.code }) { continue }

    Invoke-Api -Method Post -Path '/api/master-data/partners' -Headers $headers -Body @{
        partnerCode   = $spec.code
        partnerName   = $spec.name
        partnerType   = $spec.type
        contactPerson = '演示联系人'
        contactPhone  = '0731-88880000'
    } | Out-Null

    $newPartnerCount++
}

Write-Host "partners: 新建 $newPartnerCount"

# ── 3. 员工 + 可作业库区 ──────────────────────────────
$newEmployeeCount = 0
$existingEmployees = Get-ApiJson '/api/master-data/employees' $headers
$bindZoneIds = @($zones | Where-Object { $_.isActive -and $_.warehouseId -eq $warehouse.id } | ForEach-Object { $_.id })

for ($i = 1; $i -le $Employees; $i++) {
    $no = 'DEMO-EMP-{0:D3}' -f $i
    $found = $existingEmployees | Where-Object { $_.employeeNo -eq $no }

    if ($found) { continue }

    $resp = Invoke-Api -Method Post -Path '/api/master-data/employees' -Headers $headers -Body @{
        employeeNo   = $no
        employeeName = "演示员工-$('{0:D2}' -f $i)"
    }

    $id = ($resp.Content | ConvertFrom-Json).id

    # 只绑部分库区：真实场景里不会所有人都能操作全部库区
    $subset = $bindZoneIds | Select-Object -First ([Math]::Max(1, [Math]::Ceiling($bindZoneIds.Count / 2)))
    Invoke-Api -Method Put -Path "/api/master-data/employees/$id/zones" -Headers $headers -Body @{
        zoneIds = @($subset)
    } | Out-Null

    $newEmployeeCount++
}

Write-Host "employees: 新建 $newEmployeeCount"

# ── 4. 收货单（三种状态） ─────────────────────────────
$stamp = Get-Date -Format 'MMddHHmmss'
$receiptFlow = @('待收货', '已点收', '已上架')
$receiptSummary = @{}

for ($i = 1; $i -le $Receipts; $i++) {
    $material = $createdMaterials[($i - 1) % $createdMaterials.Count]
    $quantity = 10 + ($i * 3)
    $stage = $i % 3
    $receiptNo = "DEMO-RC-$stamp-$('{0:D2}' -f $i)"

    $resp = Invoke-Api -Method Post -Path '/api/inbound/receipts' -Headers $headers -Body @{
        receiptNo   = $receiptNo
        warehouseId = $warehouse.id
        sourceType  = 1
        supplierId  = $supplier.id
        remark      = '演示数据'
        lines       = @(@{
            materialId       = $material.id
            unitCode         = $material.baseUnitCode
            expectedQuantity = $quantity
        })
    }

    $receiptId = ($resp.Content | ConvertFrom-Json).id

    if ($stage -ge 1) {
        Invoke-Api -Method Post -Path "/api/inbound/receipts/$receiptId/lines/receive" -Headers $headers -Body @{
            lineNumber       = 1
            receivedQuantity = $quantity
            rejectedQuantity = 0
            batchNo          = "DEMO-B-$('{0:D3}' -f $i)"
        } | Out-Null
    }

    if ($stage -ge 2) {
        Invoke-Api -Method Post -Path "/api/inbound/receipts/$receiptId/lines/1/inspect-start" -Headers $headers | Out-Null
        Invoke-Api -Method Post -Path "/api/inbound/receipts/$receiptId/lines/inspect" -Headers $headers -Body @{
            lineNumber          = 1
            qualifiedQuantity   = $quantity
            unqualifiedQuantity = 0
        } | Out-Null
        Invoke-Api -Method Post -Path "/api/inbound/receipts/$receiptId/lines/1/putaway?targetLocationId=$($putawayLocation.id)" -Headers $headers | Out-Null
    }

    $key = $receiptFlow[$stage]
    if (-not $receiptSummary.ContainsKey($key)) { $receiptSummary[$key] = 0 }
    $receiptSummary[$key]++
}

$receiptText = ($receiptSummary.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '
Write-Host "receipts: $Receipts ($receiptText)"

# ── 5. 要料单（三种进度） ─────────────────────────────
# 只对「真的有可用库存」的物料建单：
# 需检物料点收后是待检状态，不参与分配；没上架的还在收货暂存位。
# 不筛的话会直接撞 422「可用库存不足」——这是业务规则，不是脚本问题。
$balances = Get-ApiJson '/api/inventory/balances?take=1000' $headers
$availableByMaterial = @{}

foreach ($row in $balances) {
    # 只统计「可用(1)」状态的余额：
    # balances 接口把待检(2)、在途(4) 的行也返回了，而分配只挑可用行——
    # 不过滤的话会算出"有库存"实际却分配不到（实测撞了两次 422）
    if ([int]$row.status -ne 1) { continue }

    $mid = [int]$row.materialId
    if (-not $availableByMaterial.ContainsKey($mid)) { $availableByMaterial[$mid] = [decimal]0 }
    $availableByMaterial[$mid] = $availableByMaterial[$mid] + [decimal]$row.available
}

$pickable = @($createdMaterials | Where-Object {
    $id = [int]$_.id
    $availableByMaterial.ContainsKey($id) -and $availableByMaterial[$id] -ge 6
})

$requisitionSummary = @{}

if ($pickable.Count -eq 0) {
    Write-Host 'requisitions: 跳过 —— 演示物料没有可用库存（先把收货单推到已上架）'
}

for ($i = 1; $i -le $Requisitions -and $pickable.Count -gt 0; $i++) {
    $material = $pickable[($i - 1) % $pickable.Count]
    $available = $availableByMaterial[[int]$material.id]

    # 取可用量的三分之一，且不超过 6：既不掏空库存，也不至于一条都建不出来
    $quantity = [Math]::Min(6, [Math]::Floor($available / 3))
    if ($quantity -lt 2) { $quantity = 2 }

    $stage = $i % 3
    $requisitionNo = "DEMO-REQ-$stamp-$('{0:D2}' -f $i)"

    $resp = Invoke-Api -Method Post -Path '/api/outbound/requisitions' -Headers $headers -Body @{
        requisitionNo = $requisitionNo
        warehouseId   = $warehouse.id
        requesterDept = '演示车间'
        requesterName = '演示计划员'
        priority      = 2
        lines         = @(@{
            materialId        = $material.id
            unitCode          = $material.baseUnitCode
            requestedQuantity = $quantity
        })
    }

    $requisitionId = ($resp.Content | ConvertFrom-Json).id
    $label = '已分配'

    if ($stage -ge 1) {
        # 走完拣货：领取 → 开始 → 扫码 → 提交
        $tasks = Get-ApiJson '/api/outbound/pick-tasks?take=200' $headers
        $task = $tasks | Where-Object { $_.requisitionNo -eq $requisitionNo } | Select-Object -First 1

        if ($task) {
            Invoke-Api -Method Post -Path "/api/outbound/pick-tasks/$($task.id)/claim?operatorId=1" -Headers $headers | Out-Null
            Invoke-Api -Method Post -Path "/api/outbound/pick-tasks/$($task.id)/start" -Headers $headers | Out-Null
            Invoke-Api -Method Post -Path "/api/outbound/pick-tasks/$($task.id)/scan?quantity=$quantity" -Headers $headers | Out-Null
            Invoke-Api -Method Post -Path "/api/outbound/pick-tasks/$($task.id)/submit" -Headers $headers | Out-Null
            $label = '待发货'
        }
    }

    if ($stage -ge 2) {
        Invoke-Api -Method Post -Path "/api/outbound/requisitions/$requisitionId/ship" -Headers $headers | Out-Null
        $label = '待接收'
    }

    if (-not $requisitionSummary.ContainsKey($label)) { $requisitionSummary[$label] = 0 }
    $requisitionSummary[$label]++
}

$requisitionText = ($requisitionSummary.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '
Write-Host "requisitions: $Requisitions ($requisitionText)"

# ── 6. 结果 ───────────────────────────────────────────
$reconcile = Get-ApiJson '/api/inventory/reconcile' $headers
$onHand = Get-ApiJson '/api/reports/inventory-onhand' $headers
$total = ($onHand | Measure-Object -Property onHand -Sum).Sum

Write-Host ''
Write-Host ("reconcile: {0} groups, {1} mismatches, onHand {2} = delta {3}" -f `
    $reconcile.comparedGroups, $reconcile.mismatchCount, $reconcile.totalOnHand, $reconcile.totalTransactionDelta)
Write-Host ("onhand total: {0}  rows: {1}" -f $total, $onHand.Count)

if ($reconcile.mismatchCount -ne 0) {
    throw '演示数据造完后对账出现差异，请检查（不应发生：全部走的是业务接口）。'
}

Write-Host '=== DEMO DATA READY ==='
