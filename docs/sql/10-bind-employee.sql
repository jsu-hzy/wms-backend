/* ============================================================================
   10-bind-employee.sql  ·  给登录账号绑定员工（可重复执行）
   ----------------------------------------------------------------------------
   为什么需要它？
   领取拣货任务时，操作人不再由客户端传参，而是从令牌里的 employee_id 取 ——
   否则任何人都能冒用别人的工号领任务，出了问题追责会追错人。
   账号没绑员工，登录后就没有 employee_id，领取会直接 422。

   规则：
   - 只处理 EmployeeId 为空的账号，不覆盖已有的绑定（那是人工配的，别乱改）
   - admin    绑定最早创建的那个员工
   - zz_picker 绑定第二个员工（没有就跳过）
   ============================================================================ */

SET NOCOUNT ON;
GO

-- admin：绑最早的员工
UPDATE u
SET EmployeeId = e.Id
FROM dbo.AppUser u
CROSS JOIN (SELECT TOP 1 Id FROM dbo.Employee ORDER BY Id) e
WHERE u.UserName = N'admin' AND u.EmployeeId IS NULL;
GO

-- zz_picker：绑第二个员工（存在才绑，避免把管理员和拣货员绑成同一个人）
UPDATE u
SET EmployeeId = e.Id
FROM dbo.AppUser u
CROSS JOIN (SELECT Id FROM dbo.Employee ORDER BY Id OFFSET 1 ROWS FETCH NEXT 1 ROWS ONLY) e
WHERE u.UserName = N'zz_picker' AND u.EmployeeId IS NULL;
GO
