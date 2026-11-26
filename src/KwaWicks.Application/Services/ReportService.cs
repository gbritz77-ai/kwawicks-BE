using KwaWicks.Application.DTOs;
using KwaWicks.Application.Interfaces;

namespace KwaWicks.Application.Services;

public class ReportService : IReportService
{
    private readonly IInvoiceRepository _invoices;
    private readonly IDeliveryOrderRepository _deliveryOrders;
    private readonly IClientRepository _clients;
    private readonly ISpeciesRepository _species;
    private readonly IClientCreditService _clientCreditService;
    private readonly IClientCreditRepository _creditRepo;
    private readonly IStaffMemberRepository _staffMembers;

    public ReportService(
        IInvoiceRepository invoices,
        IDeliveryOrderRepository deliveryOrders,
        IClientRepository clients,
        ISpeciesRepository species,
        IClientCreditService clientCreditService,
        IClientCreditRepository creditRepo,
        IStaffMemberRepository staffMembers)
    {
        _invoices = invoices;
        _deliveryOrders = deliveryOrders;
        _clients = clients;
        _species = species;
        _clientCreditService = clientCreditService;
        _creditRepo = creditRepo;
        _staffMembers = staffMembers;
    }

    public async Task<StaffStockDeductionsReportResponse> GetStaffStockDeductionsAsync(
        string? staffMemberId, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var all = await _invoices.ListAsync(null, null, ct);

        var filtered = all
            .Where(i => i.SaleType == "HubDirect")
            .Where(i => !string.IsNullOrWhiteSpace(i.StaffMemberId))
            .Where(i => i.Status != "Cancelled")
            .Where(i => staffMemberId == null || i.StaffMemberId == staffMemberId)
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to == null || i.CreatedAt <= to.Value.AddDays(1))
            .OrderByDescending(i => i.CreatedAt)
            .ToList();

        var staff = (await _staffMembers.ListAsync(ct)).ToDictionary(s => s.StaffMemberId);
        var speciesList = await _species.ListAsync(ct);
        var speciesMap = speciesList.ToDictionary(sp => sp.SpeciesId, sp => sp.Name);

        var details = filtered.Select(i =>
        {
            staff.TryGetValue(i.StaffMemberId, out var sm);
            return new StaffStockDeductionItem
            {
                InvoiceId = i.InvoiceId,
                InvoiceNumber = i.InvoiceNumber,
                StaffMemberId = i.StaffMemberId,
                StaffName = sm?.Name ?? i.StaffMemberId,
                Department = sm?.Department ?? "",
                Date = i.CreatedAt,
                PaymentType = i.PaymentType,
                PaymentStatus = i.PaymentStatus,
                SubTotal = i.SubTotal,
                VatTotal = i.VatTotal,
                GrandTotal = i.GrandTotal,
                Lines = i.Lines.Select(l => new StaffStockDeductionLine
                {
                    SpeciesId = l.SpeciesId,
                    SpeciesName = speciesMap.TryGetValue(l.SpeciesId, out var n) ? n : l.SpeciesId,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    LineTotal = l.LineTotal
                }).ToList()
            };
        }).ToList();

        // Fetch balances in parallel for all staff who appear in the report
        var staffIds = details.Select(d => d.StaffMemberId).Distinct().ToList();
        var balanceTasks = staffIds.ToDictionary(
            id => id,
            id => _clientCreditService.GetBalanceAsync(id, ct));
        await Task.WhenAll(balanceTasks.Values);
        var balances = balanceTasks.ToDictionary(kv => kv.Key, kv => kv.Value.Result);

        var summary = details
            .GroupBy(d => d.StaffMemberId)
            .Select(g => new StaffStockDeductionSummaryItem
            {
                StaffMemberId = g.Key,
                StaffName = g.First().StaffName,
                Department = g.First().Department,
                TransactionCount = g.Count(),
                TotalAmount = g.Sum(d => d.GrandTotal),
                CurrentBalance = balances.TryGetValue(g.Key, out var bal) ? bal : 0m
            })
            .OrderByDescending(s => s.TotalAmount)
            .ToList();

        return new StaffStockDeductionsReportResponse
        {
            From = from,
            To = to,
            TotalAmount = details.Sum(d => d.GrandTotal),
            Summary = summary,
            Details = details
        };
    }

    public async Task<RevenueSummaryResponse> GetRevenueSummaryAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var all = await _invoices.ListAsync(null, null, ct);

        var filtered = all
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to == null || i.CreatedAt <= to.Value.AddDays(1))
            .ToList();

        var byType = filtered
            .GroupBy(i => string.IsNullOrEmpty(i.PaymentType) ? "Unknown" : i.PaymentType)
            .Select(g => new PaymentTypeBreakdown
            {
                PaymentType = g.Key,
                Count = g.Count(),
                SubTotal = g.Sum(i => i.SubTotal),
                GrandTotal = g.Sum(i => i.GrandTotal)
            })
            .OrderBy(b => b.PaymentType)
            .ToList();

        return new RevenueSummaryResponse
        {
            From = from,
            To = to,
            TotalInvoices = filtered.Count,
            TotalSubTotal = filtered.Sum(i => i.SubTotal),
            TotalVat = filtered.Sum(i => i.VatTotal),
            TotalGrandTotal = filtered.Sum(i => i.GrandTotal),
            ByPaymentType = byType
        };
    }

    public async Task<OutstandingPaymentsResponse> GetOutstandingPaymentsAsync(CancellationToken ct = default)
    {
        var all = await _invoices.ListAsync(null, null, ct);

        var outstanding = all
            .Where(i => i.PaymentStatus == "Pending" && (i.PaymentType == "EFT" || i.PaymentType == "Credit"))
            .OrderBy(i => i.CreatedAt)
            .Select(i => new OutstandingPaymentItem
            {
                InvoiceId = i.InvoiceId,
                CustomerId = i.CustomerId,
                PaymentType = i.PaymentType,
                GrandTotal = i.GrandTotal,
                CreatedAt = i.CreatedAt,
                DaysOutstanding = (int)(DateTime.UtcNow - i.CreatedAt).TotalDays,
                ReceiptS3Key = i.ReceiptS3Key
            })
            .ToList();

        return new OutstandingPaymentsResponse
        {
            Count = outstanding.Count,
            TotalOutstanding = outstanding.Sum(o => o.GrandTotal),
            Items = outstanding
        };
    }

    public async Task<DriverPerformanceResponse> GetDriverPerformanceAsync(DateTime? from, DateTime? to, string? hubId = null, CancellationToken ct = default)
    {
        var orders = await _deliveryOrders.ListAsync(null, hubId, "Delivered", ct);

        var filtered = orders
            .Where(o => from == null || o.UpdatedAt >= from.Value)
            .Where(o => to == null || o.UpdatedAt <= to.Value.AddDays(1))
            .ToList();

        // Build invoice lookup by DeliveryOrderId for total values
        var invoices = await _invoices.ListAsync(hubId, null, ct);
        var invoiceByDo = invoices
            .Where(i => !string.IsNullOrEmpty(i.DeliveryOrderId))
            .ToDictionary(i => i.DeliveryOrderId, i => i);

        var drivers = filtered
            .GroupBy(o => o.AssignedDriverId)
            .Select(g =>
            {
                var totalValue = g
                    .Where(o => invoiceByDo.ContainsKey(o.DeliveryOrderId))
                    .Sum(o => invoiceByDo[o.DeliveryOrderId].GrandTotal);

                return new DriverPerformanceItem
                {
                    DriverId = g.Key,
                    DriverName = g.First().AssignedDriverName,
                    DeliveriesCompleted = g.Count(),
                    TotalValue = totalValue,
                    TotalLoadedQty = g.SelectMany(o => o.Lines).Sum(l => l.Quantity),
                    TotalDeadReturns = g.SelectMany(o => o.Lines).Sum(l => l.InspectedDeadQty),
                    TotalMutilatedReturns = g.SelectMany(o => o.Lines).Sum(l => l.InspectedMutilatedQty),
                    TotalShortQty = g.SelectMany(o => o.Lines).Sum(l => Math.Max(0, l.Quantity - l.DeliveredQty - l.TotalReturnedQty)),
                    TotalOverQty = g.SelectMany(o => o.Lines).Sum(l => Math.Max(0, l.DeliveredQty + l.TotalReturnedQty - l.Quantity))
                };
            })
            .OrderByDescending(d => d.TotalValue)
            .ToList();

        return new DriverPerformanceResponse { From = from, To = to, Drivers = drivers };
    }

    public async Task<ReturnsSummaryResponse> GetReturnsSummaryAsync(DateTime? from, DateTime? to, string? hubId = null, CancellationToken ct = default)
    {
        var orders = await _deliveryOrders.ListAsync(null, hubId, "Delivered", ct);

        var filtered = orders
            .Where(o => from == null || o.UpdatedAt >= from.Value)
            .Where(o => to == null || o.UpdatedAt <= to.Value.AddDays(1))
            .ToList();

        var items = filtered
            .SelectMany(o => o.Lines)
            .Where(l => l.TotalReturnedQty > 0 || l.InspectedDeadQty > 0 || l.InspectedMutilatedQty > 0
                     || l.DeliveredQty + l.TotalReturnedQty != l.Quantity)
            .GroupBy(l => l.SpeciesId)
            .Select(g => new ReturnsSummaryItem
            {
                SpeciesId = g.Key,
                TotalReturnedQty = g.Sum(l => l.TotalReturnedQty),
                DeadQty = g.Sum(l => l.InspectedDeadQty),
                MutilatedQty = g.Sum(l => l.InspectedMutilatedQty),
                ShortQty = g.Sum(l => Math.Max(0, l.Quantity - l.DeliveredQty - l.TotalReturnedQty)),
                OverQty = g.Sum(l => Math.Max(0, l.DeliveredQty + l.TotalReturnedQty - l.Quantity))
            })
            .OrderByDescending(i => i.TotalReturnedQty)
            .ToList();

        return new ReturnsSummaryResponse { From = from, To = to, Items = items };
    }

    public async Task<DeliveryStatusSummaryResponse> GetDeliveryStatusSummaryAsync(DateTime? from, DateTime? to, string? hubId = null, CancellationToken ct = default)
    {
        var all = await _deliveryOrders.ListAsync(null, hubId, null, ct);

        var filtered = all
            .Where(o => from == null || o.CreatedAt >= from.Value)
            .Where(o => to == null || o.CreatedAt <= to.Value.AddDays(1))
            .OrderByDescending(o => o.CreatedAt)
            .ToList();

        var invoices = await _invoices.ListAsync(hubId, null, ct);
        var invoiceByDo = invoices
            .Where(i => !string.IsNullOrEmpty(i.DeliveryOrderId))
            .ToDictionary(i => i.DeliveryOrderId, i => i);

        var clients = await _clients.ListAsync(1000, ct);
        var clientById = clients.ToDictionary(c => c.ClientId, c => c.ClientName);

        var items = filtered.Select(o =>
        {
            invoiceByDo.TryGetValue(o.DeliveryOrderId, out var inv);
            clientById.TryGetValue(o.CustomerId, out var clientName);
            return new DeliveryStatusItem
            {
                DeliveryOrderId = o.DeliveryOrderId,
                Status = o.Status,
                CustomerId = o.CustomerId,
                CustomerName = clientName ?? o.CustomerId,
                DriverName = o.AssignedDriverName,
                DeliveryAddress = $"{o.DeliveryAddressLine1}, {o.City}",
                TotalItems = o.Lines.Sum(l => l.Quantity),
                CreatedAt = o.CreatedAt,
                UpdatedAt = o.UpdatedAt,
                InvoiceId = inv?.InvoiceId ?? "",
                PaymentType = inv?.PaymentType ?? "",
                PaymentStatus = inv?.PaymentStatus ?? "",
                GrandTotal = inv?.GrandTotal ?? 0m
            };
        }).ToList();

        return new DeliveryStatusSummaryResponse
        {
            From = from,
            To = to,
            OpenCount = items.Count(i => i.Status == "Open"),
            InTransitCount = items.Count(i => i.Status == "OutForDelivery"),
            DeliveredCount = items.Count(i => i.Status == "Delivered"),
            Orders = items
        };
    }

    public async Task<List<InvoiceResponse>> GetInvoicesAsync(string? customerId, string? paymentStatus, DateTime? from, DateTime? to, string? hubId = null, CancellationToken ct = default)
    {
        var all = await _invoices.ListAsync(hubId, customerId, ct);

        var clients = await _clients.ListAsync(1000, ct);
        var clientMap = clients.ToDictionary(c => c.ClientId, c => c.ClientName);

        return all
            .Where(i => string.IsNullOrEmpty(paymentStatus) || i.PaymentStatus == paymentStatus)
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to == null || i.CreatedAt <= to.Value.AddDays(1))
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new InvoiceResponse
            {
                InvoiceId = i.InvoiceId,
                InvoiceNumber = i.InvoiceNumber,
                SaleType = i.SaleType,
                StaffMemberId = i.StaffMemberId,
                CustomerId = i.CustomerId,
                CustomerName = clientMap.TryGetValue(i.CustomerId, out var name)
                    ? name
                    : i.SaleType == "HubDirect" ? "Walk-in" : "—",
                HubId = i.HubId,
                DeliveryOrderId = i.DeliveryOrderId,
                CreatedByDriverId = i.CreatedByDriverId,
                Status = i.Status,
                PaymentType = i.PaymentType,
                PaymentStatus = i.PaymentStatus,
                ReceiptS3Key = i.ReceiptS3Key,
                SubTotal = i.SubTotal,
                VatTotal = i.VatTotal,
                GrandTotal = i.GrandTotal,
                AmountPaid = i.AmountPaid,
                AmountOutstanding = Math.Max(0m, i.GrandTotal - i.AmountPaid),
                CancelledAt = i.CancelledAt,
                CancelledReason = i.CancelledReason,
                CreatedAt = i.CreatedAt,
                UpdatedAt = i.UpdatedAt,
                Lines = i.Lines.Select(l => new InvoiceLineResponse
                {
                    SpeciesId = l.SpeciesId,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    VatRate = l.VatRate,
                    LineTotal = l.LineTotal
                }).ToList(),
                SplitPayments = i.SplitPayments.Select(s => new SplitPaymentLineResponse
                {
                    Method = s.Method,
                    Amount = s.Amount
                }).ToList()
            })
            .ToList();
    }

    public async Task<CustomerStatementResponse> GetCustomerStatementAsync(string customerId, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var client = await _clients.GetAsync(customerId, ct)
            ?? throw new InvalidOperationException($"Customer not found: {customerId}");

        var allInvoices = await _invoices.ListAsync(null, customerId, ct);

        var filtered = allInvoices
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to == null || i.CreatedAt <= to.Value.AddDays(1))
            .OrderBy(i => i.CreatedAt)
            .ToList();

        var allSpecies = (await _species.ListAsync(ct)).ToDictionary(s => s.SpeciesId, s => s.Name);

        var lines = filtered.Select(i => new CustomerStatementLine
        {
            InvoiceId = i.InvoiceId,
            InvoiceNumber = i.InvoiceNumber,
            Date = i.CreatedAt,
            PaymentType = i.PaymentType,
            PaymentStatus = i.PaymentStatus,
            SubTotal = i.SubTotal,
            VatTotal = i.VatTotal,
            GrandTotal = i.GrandTotal,
            Items = i.Lines.Select(l => new StatementInvoiceLine
            {
                SpeciesName = allSpecies.TryGetValue(l.SpeciesId, out var n) ? n : l.SpeciesId,
                Qty         = l.Quantity,
                UnitPrice   = l.UnitPrice,
                LineTotal   = l.LineTotal,
            }).ToList(),
        }).ToList();

        var totalGrand = lines.Sum(l => l.GrandTotal);
        var totalPaid  = lines.Where(l => l.PaymentStatus == "Paid").Sum(l => l.GrandTotal);

        return new CustomerStatementResponse
        {
            CustomerId = client.ClientId,
            CustomerName = client.ClientName,
            CustomerAddress = client.ClientAddress,
            CustomerContact = client.ClientContactDetails,
            From = from,
            To = to,
            GeneratedAt = DateTime.UtcNow,
            Lines = lines,
            TotalSubTotal = lines.Sum(l => l.SubTotal),
            TotalVat = lines.Sum(l => l.VatTotal),
            TotalGrandTotal = totalGrand,
            TotalPaid = totalPaid,
            TotalOutstanding = totalGrand - totalPaid
        };
    }

    public async Task<SpeciesRevenueResponse> GetSpeciesRevenueAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var allInvoices = await _invoices.ListAsync(null, null, ct);

        var filtered = allInvoices
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to == null || i.CreatedAt <= to.Value.AddDays(1))
            .ToList();

        var allSpecies = await _species.ListAsync(ct);
        var speciesById = allSpecies.ToDictionary(s => s.SpeciesId, s => s.Name);

        var lines = filtered
            .SelectMany(i => i.Lines.Select(l => new
            {
                l.SpeciesId,
                l.Quantity,
                l.LineTotal,
                Month = i.CreatedAt.ToString("yyyy-MM")
            }))
            .ToList();

        var months = lines.Select(l => l.Month).Distinct().OrderBy(m => m).ToList();

        var items = lines
            .GroupBy(l => l.SpeciesId)
            .Select(g => new SpeciesRevenueSummary
            {
                SpeciesId = g.Key,
                SpeciesName = speciesById.TryGetValue(g.Key, out var name) ? name : g.Key,
                TotalQty = g.Sum(l => l.Quantity),
                TotalRevenue = g.Sum(l => l.LineTotal),
                RevenueByMonth = months.ToDictionary(m => m, m => g.Where(l => l.Month == m).Sum(l => l.LineTotal))
            })
            .OrderByDescending(s => s.TotalRevenue)
            .ToList();

        return new SpeciesRevenueResponse { From = from, To = to, Months = months, Items = items };
    }

    public async Task<List<CustomerStatementResponse>> GetAllCustomerStatementsAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var clients = await _clients.ListAsync(1000, ct);

        var tasks = clients
            .Where(c => !c.IsWalkIn)
            .Select(async c =>
            {
                try { return await GetCustomerStatementAsync(c.ClientId, from, to, ct); }
                catch { return null; }
            });

        var results = await Task.WhenAll(tasks);

        return results
            .Where(s => s != null && s.Lines.Count > 0)
            .OrderBy(s => s!.CustomerName)
            .ToList()!;
    }

    public async Task<List<MyDeliveryItem>> GetMyDeliveriesAsync(string driverId, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var orders = await _deliveryOrders.ListAsync(driverId, null, "Delivered", ct);

        var filtered = orders
            .Where(o => from == null || o.UpdatedAt >= from.Value)
            .Where(o => to == null || o.UpdatedAt <= to.Value.AddDays(1))
            .ToList();

        var invoices = await _invoices.ListAsync(null, null, ct);
        var invoiceByDo = invoices
            .Where(i => !string.IsNullOrEmpty(i.DeliveryOrderId))
            .ToDictionary(i => i.DeliveryOrderId, i => i);

        return filtered
            .OrderByDescending(o => o.UpdatedAt)
            .Select(o =>
            {
                invoiceByDo.TryGetValue(o.DeliveryOrderId, out var inv);
                return new MyDeliveryItem
                {
                    DeliveryOrderId = o.DeliveryOrderId,
                    InvoiceId = inv?.InvoiceId ?? "",
                    CustomerId = o.CustomerId,
                    DeliveryAddress = $"{o.DeliveryAddressLine1}, {o.City}",
                    CompletedAt = o.UpdatedAt,
                    GrandTotal = inv?.GrandTotal ?? 0m,
                    PaymentType = inv?.PaymentType ?? "",
                    PaymentStatus = inv?.PaymentStatus ?? ""
                };
            })
            .ToList();
    }

    public async Task<ClientCreditStatementResponse> GetClientCreditStatementAsync(
        string clientId,
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var client = await _clients.GetAsync(clientId, ct)
            ?? throw new InvalidOperationException($"Customer not found: {clientId}");

        var ledger = await _clientCreditService.GetLedgerAsync(clientId, ct);

        // Sort all entries chronologically so running balance is correct
        var allEntries = ledger.Entries.OrderBy(e => e.CreatedAt).ToList();

        // Opening balance = sum of all entries strictly before the from date
        var openingBalance = from.HasValue
            ? allEntries.Where(e => e.CreatedAt < from.Value).Sum(e => e.Amount)
            : 0m;

        // Filter to the requested date range
        var inRange = allEntries
            .Where(e => from == null || e.CreatedAt >= from.Value)
            .Where(e => to == null   || e.CreatedAt <= to.Value)
            .ToList();

        // Load invoices and species names for InvoiceCharge entries
        var invoiceIds = inRange
            .Where(e => e.EntryType == "InvoiceCharge" && !string.IsNullOrWhiteSpace(e.Reference))
            .Select(e => e.Reference)
            .Distinct()
            .ToList();

        var invoiceMap  = new Dictionary<string, List<StatementInvoiceLine>>();
        var allSpeciesMap = (await _species.ListAsync(ct)).ToDictionary(s => s.SpeciesId, s => s.Name);

        foreach (var invoiceId in invoiceIds)
        {
            var invoice = await _invoices.GetAsync(invoiceId, ct);
            if (invoice is null) continue;
            invoiceMap[invoiceId] = invoice.Lines.Select(l => new StatementInvoiceLine
            {
                SpeciesName = allSpeciesMap.TryGetValue(l.SpeciesId, out var n) ? n : l.SpeciesId,
                Qty         = l.Quantity,
                UnitPrice   = l.UnitPrice,
                LineTotal   = l.LineTotal,
            }).ToList();
        }

        // Build statement lines with a running balance
        var running = openingBalance;
        var lines = inRange.Select(e =>
        {
            running += e.Amount;
            invoiceMap.TryGetValue(e.Reference ?? "", out var items);
            return new ClientCreditStatementLine
            {
                Date            = e.CreatedAt,
                EntryType       = e.EntryType,
                PaymentMethod   = e.PaymentMethod,
                Description     = !string.IsNullOrWhiteSpace(e.Notes)
                                      ? e.Notes
                                      : e.Reference,
                CreatedByUserId = e.CreatedByUserId,
                Amount          = e.Amount,
                RunningBalance  = running,
                Items           = items ?? new(),
            };
        }).ToList();

        var totalDeposits = inRange.Where(e => e.Amount > 0).Sum(e => e.Amount);
        var totalCharges  = inRange.Where(e => e.Amount < 0).Sum(e => Math.Abs(e.Amount));

        return new ClientCreditStatementResponse
        {
            CustomerId      = client.ClientId,
            CustomerName    = client.ClientName,
            CustomerAddress = client.ClientAddress,
            CustomerContact = client.ClientContactDetails,
            From            = from,
            To              = to,
            GeneratedAt     = DateTime.UtcNow,
            OpeningBalance  = openingBalance,
            Lines           = lines,
            TotalDeposits   = totalDeposits,
            TotalCharges    = totalCharges,
            ClosingBalance  = running   // final running value after all in-range entries
        };
    }

    public async Task<SalesReportResponse> GetSalesReportAsync(
        DateTime? from,
        DateTime? to,
        CancellationToken ct = default)
    {
        var invoicesTask = _invoices.ListAsync(null, null, ct);
        var clientsTask  = _clients.ListAsync(500, ct);
        var speciesTask  = _species.ListAsync(ct);
        var staffTask    = _staffMembers.ListAsync(ct);
        await Task.WhenAll(invoicesTask, clientsTask, speciesTask, staffTask);

        var clientMap  = clientsTask.Result.ToDictionary(c => c.ClientId);
        var staffMap   = staffTask.Result.ToDictionary(s => s.StaffMemberId, s => s.Name);
        var speciesMap = speciesTask.Result.ToDictionary(s => s.SpeciesId, s => s.Name);

        var rows = invoicesTask.Result
            .Where(i => i.Status != "Cancelled")
            .Where(i => i.SaleType != "HubStock")   // internal stock transfers, not customer sales
            .Where(i => from == null || i.CreatedAt >= from.Value)
            .Where(i => to   == null || i.CreatedAt <= to.Value.AddDays(1))
            .OrderBy(i => i.CreatedAt)
            .SelectMany(inv =>
            {
                clientMap.TryGetValue(inv.CustomerId, out var client);
                staffMap.TryGetValue(inv.CustomerId, out var staffName);
                var displayName = client?.ClientName ?? staffName ?? "(Unknown)";
                return inv.Lines.Select(line =>
                {
                    speciesMap.TryGetValue(line.SpeciesId, out var speciesName);
                    return new SalesReportRow
                    {
                        InvoiceId     = inv.InvoiceId,
                        InvoiceNumber = inv.InvoiceNumber,
                        Date          = inv.CreatedAt,
                        ClientId      = inv.CustomerId,
                        ClientName    = displayName,
                        IsWalkIn      = client?.IsWalkIn ?? false,
                        SpeciesId     = line.SpeciesId,
                        SpeciesName   = speciesName ?? line.SpeciesId,
                        Qty           = line.Quantity,
                        UnitPrice     = line.UnitPrice * (1 + line.VatRate),
                        LineTotal     = line.LineTotal,
                        PaymentType   = inv.PaymentType,
                        SaleType      = inv.SaleType,
                        // Prorate split amounts to this species line so per-line totals are accurate.
                        SplitPayments = inv.SplitPayments.Count > 0 && inv.GrandTotal > 0
                            ? inv.SplitPayments.Select(sp => new SplitPaymentReportLine
                              {
                                  Method = sp.Method,
                                  Amount = Math.Round(sp.Amount / inv.GrandTotal * line.LineTotal, 2)
                              }).ToList()
                            : inv.SplitPayments.Select(sp => new SplitPaymentReportLine { Method = sp.Method, Amount = sp.Amount }).ToList(),
                    };
                });
            })
            .ToList();

        return new SalesReportResponse { From = from, To = to, Rows = rows };
    }

    public async Task<List<ClientBalanceSummary>> GetClientBalancesAsync(DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var clientsTask = _clients.ListAsync(1000, ct);
        // Fetch all ledger entries in one scan; use from=null so we get history for opening balance too
        var allEntriesTask = _creditRepo.ListAllAsync(null, null, ct);

        await Task.WhenAll(clientsTask, allEntriesTask);

        var clientMap = clientsTask.Result
            .Where(c => !c.IsWalkIn)
            .ToDictionary(c => c.ClientId);

        var grouped = allEntriesTask.Result
            .Where(e => clientMap.ContainsKey(e.ClientId))
            .GroupBy(e => e.ClientId);

        var fromUtc = from?.ToUniversalTime();
        var toUtc   = to?.AddDays(1).ToUniversalTime();

        var result = new List<ClientBalanceSummary>();

        foreach (var grp in grouped)
        {
            var ordered = grp.OrderBy(e => e.CreatedAt).ToList();

            var openingBalance = fromUtc.HasValue
                ? ordered.Where(e => e.CreatedAt < fromUtc.Value).Sum(e => e.Amount)
                : 0m;

            var inRange = ordered
                .Where(e => fromUtc == null || e.CreatedAt >= fromUtc.Value)
                .Where(e => toUtc   == null || e.CreatedAt <  toUtc.Value)
                .ToList();

            var totalDeposits = inRange.Where(e => e.Amount > 0).Sum(e => e.Amount);
            var totalCharges  = inRange.Where(e => e.Amount < 0).Sum(e => Math.Abs(e.Amount));
            var closingBalance = openingBalance + inRange.Sum(e => e.Amount);

            clientMap.TryGetValue(grp.Key, out var client);
            result.Add(new ClientBalanceSummary
            {
                CustomerId     = grp.Key,
                CustomerName   = client?.ClientName ?? grp.Key,
                From           = from,
                To             = to,
                OpeningBalance = openingBalance,
                TotalDeposits  = totalDeposits,
                TotalCharges   = totalCharges,
                ClosingBalance = closingBalance,
            });
        }

        return result.OrderBy(r => r.CustomerName).ToList();
    }
}
