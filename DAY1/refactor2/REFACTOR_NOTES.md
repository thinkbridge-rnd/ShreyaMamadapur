# Refactor notes

## 1. Invalid delivery dates are silently ignored

- **What I found** — The handler calls `DateTime.Parse` inside an empty
  `catch { }`. If parsing fails, `deliveryDate` stays `null`.
- **Consequence** — A customer can provide a malformed delivery date and
  still get `201 Created`. The order is saved without the requested date.
- **Intended fix** — Use `DateTime.TryParse` and return `400 Bad Request`
  when a supplied date is invalid. Keep the delivery date optional when
  the customer leaves it out.

## 2. The request crashes if the coupon code is missing

- **What I found** — When `UseCoupon` is true, the code calls `.Trim()` on
  `CouponCode` without checking if the customer sent a code.
- **Consequence** — If the code is missing, the request can fail with a
  server error instead of telling the customer what to fix.
- **Intended fix** — If `UseCoupon` is true and the code is missing or
  blank, return `400 Bad Request` with a message asking for a coupon code.

## 3. The order continues when the duplicate check fails

- **What I found** — `duplicate` starts as `false`. If the database query
  fails, the empty `catch` leaves it at `false`.
- **Consequence** — The code can try to save the order even though it
  could not check whether the customer already placed it.
- **Intended fix** — Remove the empty `catch` so a failed duplicate
  check stops the request before it tries to save the order.

## 4. An order can be saved without counting the coupon use

- **What I found** — The code saves the order first, then updates the
  coupon usage count in a separate save.
- **Consequence** — If the coupon update never gets saved, the customer
  still gets the discount, but that use is missing from the coupon count.
  This can let the coupon be used more times than its limit.
- **Intended fix** — Save the order and the coupon usage update in the
  same transaction so they succeed or fail together.


## 5. CreateOrder does too much

- **What I found** — `CreateOrder` validates the request, calculates
  the price, reads and writes database records, and builds the HTTP response.
- **Consequence** — A change to a pricing rule means working through code
  for validation, database writes, and HTTP responses. It also makes the
  pricing rules hard to test on their own.
- **Intended fix** — Keep request checks and HTTP responses in the
  controller, move order rules into a service, and move database reads
  and writes into a repository.

## 6. Error responses use different formats

- **What I found** — Some error responses put the message in `error`,
  others use `message`, and some return a list in `errors`.
- **Consequence** — A client has to check several fields to figure out
  what to show the customer.
- **Intended fix** — Use a consistent error response format with a
  message and room for extra details, such as a list of invalid fields.

## 7. Business rules use hardcoded values

- **What I found** — Several important values are written directly in the code:
  - Customer tiers `"STANDARD"`, `"SILVER"`, and `"GOLD"`, with 5% off for
    Silver and 10% off for Gold.
  - Bulk discounts of 5% at 10 items and 10% at 50 items, plus a 50% cap
    on the total discount.
  - Shipping methods `"STANDARD"` and `"EXPRESS"`, and `"US"` as the
    country that gets domestic shipping and tax rules.
  - Domestic shipping starts at `5.99` and adds `1.25` per kg over 2 kg.
    International shipping starts at `19.99` and adds `4` per kg over 1 kg.
    Express shipping adds `12`.
  - A 2-minute window for checking whether an order is a duplicate.
  - The `"ORD-"` prefix and `1000` offset used to build order numbers.
  - The starting order status `"NEW"`, which is written in both the
    `Order` class and `CreateOrder`.

- **Consequence** — You have to read the surrounding code to understand
  what a number like `0.5m` means. When the same value appears in more
  than one place, someone can update one copy and miss another.

- **Intended fix** — Give the rates, fees, and thresholds clear names,
  like the existing `FreeShippingThreshold` and `DomesticTaxRate`.
  Put shared values such as shipping methods and order statuses in one
  place so each rule has a clear source.

## 8. The return type hides what the endpoint sends back

- **What I found** — `CreateOrder` returns `Task<object>`, so the method
  signature gives no details about its success or error responses.
- **Consequence** — A developer has to read through the whole method
  to see what the API can send back.
- **Intended fix** — Use named types for the response bodies and declare
  the possible HTTP results with `TypedResults`.

## 9. An audit log write can fail silently

- **What I found** — The code writes the audit entry after committing
  the order. An empty `catch` ignores any error from the audit write.
- **Consequence** — The customer can get `201 Created` while the audit
  entry is missing, and the failure goes unreported.
- **Intended fix** — If the audit entry is required, save it in the
  same transaction as the order. If it is optional, log the write
  failure so the team can investigate.

## 10. Two orders can get the same order number

- **What I found** — The code uses `Orders.Count()` to build the order
  number. Two requests can read the same count before either saves.
- **Consequence** — Both requests can generate the same order number,
  making it hard to tell which order a customer is referring to.
- **Intended fix** — Generate the order number using a unique value
  from the database and enforce uniqueness on the order number column.