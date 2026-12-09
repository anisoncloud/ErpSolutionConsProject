using Erp.Core.Contracts.Accounting;
using Erp.Modules.PurchaseInventory.DTOs;
using Erp.Modules.PurchaseInventory.Enums;
using Erp.Modules.PurchaseInventory.Services;
using Xunit;

namespace Erp.Modules.PurchaseInventory.Tests.Services
{
    /// <summary>The selling fields Sales reads from the product: service flag, VAT-inclusive flag and sales VAT code.</summary>
    public class SellingFieldsTests : ServiceTestBase
    {
        private const int Vat15 = 3;

        private ProductCatalogService CatalogWithVat() => new(Uow(), As("buyer"), new FakeGateway());

        private ProductDto NewProduct() => new()
        {
            Code = "SVC1", Name = "Repair", CategoryId = CategoryId, UnitOfMeasureId = UnitId, IsStocked = false, IsService = true,
            SalePrice = 230, PriceIncludesVat = true, SalesVatCodeId = Vat15
        };

        [Fact]
        public async Task Saves_and_reads_the_selling_fields()
        {
            var id = await CatalogWithVat().SaveProductAsync(NewProduct());
            var p = (await Catalog().GetProductAsync(id))!;
            Assert.True(p.IsService);
            Assert.True(p.PriceIncludesVat);
            Assert.Equal(Vat15, p.SalesVatCodeId);
            Assert.Equal(new[] { Vat15 }, (await CatalogWithVat().ListSalesVatCodesAsync()).Select(t => t.Id));
            Assert.Empty(await Catalog().ListSalesVatCodesAsync());   // no Accounting
        }

        [Fact]
        public async Task A_service_cannot_be_stocked()
        {
            var dto = NewProduct();
            dto.IsStocked = true;
            await Refused(() => CatalogWithVat().SaveProductAsync(dto), "never stocked");
        }

        [Fact]
        public async Task The_vat_code_must_be_an_active_output_code_when_accounting_is_there()
        {
            var dto = NewProduct();
            dto.SalesVatCodeId = 77;
            await Refused(() => CatalogWithVat().SaveProductAsync(dto), "not an active output VAT code");
            // Without Accounting the code cannot be checked, so it is kept.
            Assert.True(await Catalog().SaveProductAsync(dto) > 0);
        }

        [Fact]
        public async Task Switching_the_vat_inclusive_flag_is_kept_in_the_price_history()
        {
            var id = await CatalogWithVat().SaveProductAsync(NewProduct());
            var dto = (await Catalog().GetProductAsync(id))!;
            dto.PriceIncludesVat = false;
            await CatalogWithVat().SaveProductAsync(dto);

            var sale = (await Catalog().GetPriceHistoryAsync(id)).Where(h => h.Kind == PriceKind.Sale).ToList();
            Assert.Equal(2, sale.Count);
            Assert.Contains(sale, h => h.Note == "Now before VAT");
        }

        private class FakeGateway : ISalesAccountingGateway
        {
            public Task<IReadOnlyList<PostingAccountDto>> ListPostingAccountsAsync() =>
                Task.FromResult<IReadOnlyList<PostingAccountDto>>(Array.Empty<PostingAccountDto>());
            public Task<IReadOnlyList<SalesTaxCodeDto>> ListSalesTaxCodesAsync() =>
                Task.FromResult<IReadOnlyList<SalesTaxCodeDto>>(new[] { new SalesTaxCodeDto(Vat15, "VAT15", "VAT 15%", 15) });
        }
    }
}
