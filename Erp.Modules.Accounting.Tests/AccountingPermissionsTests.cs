using Erp.Modules.Accounting.Security;
using Xunit;

namespace Erp.Modules.Accounting.Tests
{
    public class AccountingPermissionsTests
    {
        [Fact]
        public void All_permissions_are_unique_and_prefixed()
        {
            Assert.Equal(AccountingPermissions.All.Count, AccountingPermissions.All.Distinct().Count());
            Assert.All(AccountingPermissions.All, p => Assert.StartsWith("Accounting.", p));
        }
    }
}
