// Budget on the resource group (D-59): a notice at 50 % and 80 % of actual cost, at 100 % of forecast cost and at 100 % of actual
// cost. A budget warns; it stops nothing. With no e-mail address given, the owners of the resource group are notified.
param name string
param amount int
param startDate string
param contactEmails array

var contactRoles = empty(contactEmails) ? ['Owner'] : []
var thresholds = [
  { key: 'actual50', threshold: 50, type: 'Actual' }
  { key: 'actual80', threshold: 80, type: 'Actual' }
  { key: 'forecast100', threshold: 100, type: 'Forecasted' }
  { key: 'actual100', threshold: 100, type: 'Actual' }
]

resource budget 'Microsoft.Consumption/budgets@2026-06-01' = {
  name: name
  properties: {
    category: 'Cost'
    amount: amount
    timeGrain: 'Monthly'
    timePeriod: { startDate: startDate }
    notifications: reduce(
      thresholds,
      {},
      (all, t) =>
        union(all, {
          '${t.key}': {
            enabled: true
            operator: 'GreaterThanOrEqualTo'
            threshold: t.threshold
            thresholdType: t.type
            contactEmails: contactEmails
            contactRoles: contactRoles
          }
        })
    )
  }
}
