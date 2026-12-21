-- Logins and HRM employees that are not paired (read-only check).
-- Every login (identity.Users) should belong to one HRM employee (hrm.Employees.UserId), and every employee made from
-- HRM > Employee > Create should have a login. Before the 2026-12-22 fix, a failed employee save could leave a login behind.

-- 1. Logins with no employee (the seeded admin@erp.com is expected here).
SELECT u.Id, u.Email, u.FullName, u.EmployeeCode, u.CreatedAt, u.CreatedBy,
       STRING_AGG(r.Name, ', ') AS Roles
FROM identity.Users u
LEFT JOIN hrm.Employees e ON e.UserId = u.Id AND e.IsDeleted = 0
LEFT JOIN identity.UserRoles ur ON ur.UserId = u.Id
LEFT JOIN identity.Roles r ON r.Id = ur.RoleId
WHERE u.IsDeleted = 0 AND e.Id IS NULL
GROUP BY u.Id, u.Email, u.FullName, u.EmployeeCode, u.CreatedAt, u.CreatedBy
ORDER BY u.CreatedAt;

-- 2. Employees with no login, or whose login no longer exists.
SELECT e.Id, e.EmployeeCode, e.FullName, e.Email, e.UserId, e.IsActive, e.CreatedAt
FROM hrm.Employees e
LEFT JOIN identity.Users u ON u.Id = e.UserId AND u.IsDeleted = 0
WHERE e.IsDeleted = 0 AND u.Id IS NULL
ORDER BY e.CreatedAt;

-- 3. Logins linked to more than one employee.
SELECT e.UserId, COUNT(*) AS Employees, STRING_AGG(e.EmployeeCode, ', ') AS Codes
FROM hrm.Employees e
WHERE e.IsDeleted = 0 AND e.UserId IS NOT NULL
GROUP BY e.UserId
HAVING COUNT(*) > 1;
