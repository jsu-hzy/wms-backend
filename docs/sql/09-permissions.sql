/* ============================================================================
   09-permissions.sql  ·  权限点补充（可重复执行）
   ----------------------------------------------------------------------------
   为什么需要它？
   B4 给「库存域写操作」（盘点建计划/开始/录数/过账）加了 inventory.adjust 权限点。
   权限点与角色授权存在数据库里，不补这一行，管理员登录后也拿不到该权限 ——
   界面上点盘点会直接 403，看起来像功能坏了。

   只做两件事：
   1. 缺 inventory.adjust 就插入；
   2. 把它授给 ADMIN 角色（其他角色按需在界面上配）。

   幂等：两条都带存在性判断，可反复执行。
   ============================================================================ */

SET NOCOUNT ON;
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Permission WHERE PermissionCode = N'inventory.adjust')
BEGIN
    INSERT dbo.Permission (PermissionCode, PermissionName, PermissionType, ParentId, SortOrder)
    VALUES (N'inventory.adjust', N'库存调整（盘点过账）', 2, NULL, 60);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM dbo.RolePermission rp
    JOIN dbo.Permission p ON p.Id = rp.PermissionId
    JOIN dbo.AppRole r ON r.Id = rp.RoleId
    WHERE p.PermissionCode = N'inventory.adjust' AND r.RoleCode = N'ADMIN')
BEGIN
    INSERT dbo.RolePermission (RoleId, PermissionId)
    SELECT r.Id, p.Id
    FROM dbo.AppRole r
    CROSS JOIN dbo.Permission p
    WHERE r.RoleCode = N'ADMIN' AND p.PermissionCode = N'inventory.adjust';
END
GO
