# Azure unit prices used in the cost estimate

The first table below was retrieved on **2026-12-08** for the budget scenario (D-59); all other tables were retrieved on **2026-12-05** from the public Azure Retail Prices API (`https://prices.azure.com/api/retail/prices`, no
authentication, `currencyCode='EUR'`). They are **pay-as-you-go list prices in euro, excluding VAT**, unless the row says otherwise.
Monthly figures use **730 hours** per month (the convention of the Azure pricing calculator).

Re-run any row with:

```bash
curl -s -G "https://prices.azure.com/api/retail/prices" \
  --data-urlencode "currencyCode=EUR" \
  --data-urlencode "\$filter=<filter from the table>"
```

## Prices of 2026-12-08 for the budget scenario (D-59)

Retrieved on **2026-12-08** from the same API with `api-version=2023-01-01-preview`, `currencyCode=EUR`, region **Sweden Central**,
Linux, pay-as-you-go, excluding VAT, with a generic client name (`curl -A "price-estimate-script"`). Monthly = × 730 hours (calculated).
The tables further down are the retrieval of 2026-12-05 and are not repeated here where the price did not change.

| Meter | Filter (besides `armRegionName eq 'swedencentral'`) | Unit | Price | Monthly |
|---|---|---|---|---|
| Container Apps vCPU, active | `serviceName eq 'Azure Container Apps'` | per vCPU-second | $0.000024 → €0.00002188 (× 0.911535) | – |
| Container Apps memory, active | same | per GiB-second | $0.000003 → €0.000002735 | – |
| Container Apps vCPU, idle (only with a minimum above zero) | same | per vCPU-second | $0.000003 → €0.000002735 | – |
| Container Apps requests | same | per million | €0.364614 ($0.40; the ratio 0.911535 is taken from this pair) | – |
| Container Apps Dedicated plan management | same | per hour | €0.091154 | €66.54 |
| Container Apps "Environment Management Hour", "Environment Private Endpoint", "Environment Planned Maintenance Hour" (effective 2026-11-01) | same | per hour | €0.091154 | €66.54 |
| PostgreSQL flexible server Burstable B1ms | `serviceName eq 'Azure Database for PostgreSQL'`, product `… Flexible Server Burstable BS Series Compute` | per hour | €0.018140 | €13.24 |
| PostgreSQL flexible server Burstable B2s | same | per hour | €0.036279 | €26.48 |
| PostgreSQL flexible server Burstable B2ms | same | per hour | €0.072558 | €52.97 |
| PostgreSQL storage (Premium SSD) | product `… Flexible Server Storage` | per GiB-month | €0.124789 | 32 GiB €3.99; 64 GiB €7.99 |
| PostgreSQL backup storage, LRS | product `… Flexible Server Backup Storage` | per GB-month | €0.093888 | – |
| VM B2als v2 (2 vCPU, 4 GiB) | `serviceName eq 'Virtual Machines' and armSkuName eq 'Standard_B2als_v2'` | per hour | €0.035459 | €25.89 |
| VM B2as v2 (2 vCPU, 8 GiB) | `armSkuName eq 'Standard_B2as_v2'` | per hour | €0.070917 | €51.77 |
| VM B2s / B2ms | `armSkuName eq 'Standard_B2s'` / `'Standard_B2ms'` | per hour | €0.039378 / €0.078757 | €28.75 / €57.49 |
| VM B2pls v2 / B2ps v2 (ARM, 4 / 8 GiB) | `armSkuName eq 'Standard_B2pls_v2'` / `'Standard_B2ps_v2'` | per hour | €0.031357 / €0.062714 | €22.89 / €45.78 |
| VM D2as v6 | `armSkuName eq 'Standard_D2as_v6'` | per hour | €0.088419 | €64.55 |
| Reservation, 1 year, B2als v2 / B2as v2 | `priceType eq 'Reservation'` | per year | €183.22 / €366.44 | €15.27 / €30.54 |
| Reservation, 3 years, B2as v2 | same | per 3 years | €708.26 | €19.67 |
| Managed disk Standard SSD E4 (32 GiB) / E6 (64) / E10 (128) / E15 (256) | `serviceName eq 'Storage'`, product `Standard SSD Managed Disks` | per month | €2.19 / €4.38 / €8.75 / €17.50 | – |
| Managed disk Premium SSD P4 / P6 / P10 | product `Premium SSD Managed Disks` | per month | €5.29 / €10.23 / €19.76 | – |
| Disk snapshots, Standard SSD LRS / Standard HDD | product `… Snapshots` | per GB-month | €0.132 / €0.0456 | – |
| Public IP address, standard, static | `serviceName eq 'Virtual Network'`, meter `Standard IPv4 Static Public IP` | per hour | €0.004558 | €3.33 |
| Azure Backup, protected VM instance (50–500 GB) + LRS storage | `serviceName eq 'Backup'` | per month / per GB | €9.12 / €0.0204 | – |
| Key Vault Standard operations | `serviceName eq 'Key Vault'` | per 10,000 | €0.027346 | – |
| Log Analytics ingestion after the first 5 GB / retention beyond the included days | `serviceName eq 'Log Analytics'` | per GB / per GB-month | €2.725491 / €0.1185 | – |
| Container Registry Basic | `serviceName eq 'Container Registry'` | per day | €0.151862 | €4.62 |
| Azure Files, pay-as-you-go Hot LRS data / write operations | `serviceName eq 'Storage'`, product `Files v2` | per GB-month / per 10,000 | €0.024703 / €0.05925 | – |
| Blob Hot LRS / Cool LRS | product `General Block Blob v2` | per GB-month | €0.016772 / €0.009115 | – |
| Internet egress after the first 100 GB | `serviceName eq 'Bandwidth'` | per GB | €0.079304 | – |
| Azure DNS public zone | `serviceName eq 'Azure DNS'` | per zone-month | €0.455768 | – |
| Static Web Apps Standard (the Free plan has no meter) | `serviceName eq 'Azure Static Web Apps'` | per app-month | €8.20 | – |

Not retrieved: the standard load balancer that a Container Apps environment in a custom network adds (the API returned no row for
`serviceName eq 'Load Balancer'` in Sweden Central on 2026-12-08). Free grants (Container Apps 180,000 vCPU-s, 360,000 GiB-s and 2 M
requests a month; Log Analytics 5 GB; egress 100 GB) are from Learn, not from the price API.

## Precision note (Container Apps)

The API rounds EUR prices to four decimals in the default API version, so per-second Container Apps meters come back as `0.0`. With
`api-version=2023-01-01-preview` they come back with six decimals (for example Sweden Central vCPU active `0.000022`). The estimate uses the
**USD meter × 0.9116**, the EUR/USD ratio of the same API's request meter (West Europe `0.5105 / 0.56`, Sweden Central `0.3646 / 0.40`),
because the six-decimal EUR values are themselves rounded by up to ±15 %.

## Azure Container Apps (Consumption plan)

Filter: `serviceName eq 'Azure Container Apps' and armRegionName eq '<region>' and skuName eq 'Standard'`

| Meter | Unit | Sweden Central | West Europe | Source value |
|---|---|---|---|---|
| vCPU active | per vCPU-second | €0.00002188 | €0.00003099 | USD 0.000024 / 0.000034 × 0.9116 |
| Memory active | per GiB-second | €0.000002735 | €0.000003646 | USD 0.000003 / 0.000004 × 0.9116 |
| vCPU idle | per vCPU-second | €0.000002735 | €0.000003646 | USD 0.000003 / 0.000004 × 0.9116 |
| Memory idle | per GiB-second | €0.000002735 | €0.000003646 | USD 0.000003 / 0.000004 × 0.9116 |
| Requests | per million | €0.3646 | €0.5105 | EUR, direct |
| Savings plan, vCPU active (1 yr / 3 yr) | per vCPU-second | €0.000019 / €0.000018 | €0.000026 / €0.000026 | `savingsPlan` field, preview API |
| Environment management / Dedicated plan management | per hour | €0.0912 | €0.0912 | only charged for Dedicated profiles, private endpoints or planned maintenance (see README sources) |

Free grant per subscription per month: 180,000 vCPU-seconds, 360,000 GiB-seconds, 2 million requests (Learn, *Billing in Azure Container
Apps*).

## Azure Database for PostgreSQL – Flexible Server

Filter: `serviceName eq 'Azure Database for PostgreSQL' and armRegionName eq '<region>' and priceType eq 'Consumption'`

| Item | Unit | Sweden Central | West Europe |
|---|---|---|---|
| Burstable B1ms (1 vCore, 2 GiB) | per hour | €0.0181 | €0.0181 |
| Burstable B2s (2 vCore, 4 GiB) | per hour | €0.0363 | €0.0726 |
| Burstable B2ms (2 vCore, 8 GiB) | per hour | €0.0726 | €0.1451 |
| General Purpose Ddsv5 | per vCore-hour | €0.0852 | €0.0966 |
| General Purpose Ddsv5, 2 vCore | per hour | €0.1705 | €0.1932 |
| General Purpose Ddsv5, 1-yr reservation | per vCore per year | €426.60 | €507.73 |
| General Purpose Ddsv5, 3-yr reservation | per vCore per 3 years | €853.20 | €1,014.54 |
| Storage (Premium SSD and Premium SSD v2) | per GB-month | €0.1248 | €0.1248 |
| Premium SSD v2 extra IOPS (not used: 3,000 IOPS are included) | per IOPS-month | not retrieved | €0.0237 |
| Backup storage LRS (above the free allowance) | per GB-month | €0.0939 | €0.0939 |

**Cross-check of the Burstable meters.** West Europe B2s/B2ms are exactly twice the Sweden Central meters, which looked like a unit
mismatch. The Azure pricing calculator's data endpoint (`https://azure.microsoft.com/api/v3/pricing/postgresql/calculator/`, USD) gives the
same 2:1 ratio: B2s $0.0796/h in West Europe vs $0.0398/h in Sweden Central; B2ms $0.1592/h vs $0.0796/h. The regional difference is real.

## Compute for the self-hosted PostgreSQL 19 alternative (Linux pay-as-you-go)

Filter: `serviceName eq 'Virtual Machines' and armRegionName eq '<region>' and priceType eq 'Consumption' and armSkuName eq '<sku>'`
(Windows, Spot and Low Priority rows excluded)

| Item | Unit | Sweden Central | West Europe |
|---|---|---|---|
| VM B2ms | per hour | €0.0788 | €0.0875 |
| VM E2as v6 | per hour | €0.1167 | €0.1313 |
| VM D2as v6 | per hour | €0.0884 | €0.1003 |
| Premium SSD P6 LRS (64 GiB) | per month | €10.23 | €10.23 |
| Premium SSD P10 LRS (128 GiB) | per month | €19.76 | €19.76 |
| Premium SSD P15 LRS (256 GiB) | per month | €38.11 | €38.11 |

## App Service (Linux), for the hosting comparison

Filter: `serviceName eq 'Azure App Service' and armRegionName eq '<region>' and priceType eq 'Consumption' and skuName eq '<sku>'`

| Plan | Unit | Sweden Central | West Europe |
|---|---|---|---|
| Basic B1 | per hour | €0.0164 | €0.0164 |
| Basic B2 | per hour | €0.0328 | €0.0328 |
| Premium v3 P0v3 | per hour | €0.0811 | €0.0811 |
| Premium v3 P1v3 | per hour | €0.1623 | €0.1623 |

## Supporting services

| Item | Filter (abridged) | Unit | Sweden Central | West Europe |
|---|---|---|---|---|
| Log Analytics, Analytics Logs ingestion (after the free 5 GB) | `serviceName eq 'Log Analytics'` | per GB | €2.7255 | €2.7255 |
| Log Analytics, retention beyond the free period | same | per GB-month | €0.1185 | €0.1185 |
| Key Vault Standard, operations | `serviceName eq 'Key Vault' and meterName eq 'Operations'` | per 10,000 | €0.0273 | €0.0273 |
| Key Vault Standard, advanced key operations | `serviceName eq 'Key Vault'` | per 10,000 | – | €0.1367 |
| Container Registry Basic | `serviceName eq 'Container Registry'` | per day | €0.1519 | €0.1519 |
| Blob Storage Hot LRS | `productName eq 'Blob Storage' and skuName eq 'Hot LRS'` | per GB-month | €0.0168 | €0.0179 |
| Blob Storage Cool LRS | `skuName eq 'Cool LRS'` | per GB-month | €0.0091 | €0.0091 |
| Azure Files (Files v2) Hot LRS | `productName eq 'Files v2' and skuName eq 'Hot LRS'` | per GB-month | €0.0247 | €0.0247 |
| Azure Files write operations | same | per 10,000 | €0.0592 | €0.0640 |
| Internet egress, Microsoft network routing (first 100 GB free) | `serviceName eq 'Bandwidth'`, product `Rtn Preference: MGN` | per GB, 100 GB – 10 TB | €0.0793 | €0.0793 |
| Inter-availability-zone transfer | same | per GB | €0.0091 | €0.0091 |
| Azure DNS public zone (first 25 zones) | `serviceName eq 'Azure DNS' and meterName eq 'Public Zone'` | per zone-month | €0.4558 | €0.4558 |
