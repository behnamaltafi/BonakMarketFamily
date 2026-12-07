Feature: Standalone ERP customer workflows
  Customer association must never depend on automatic login or registration.

  Scenario: A new customer is not created during lookup
    Given a registered native customer with a verified mobile
    And the ERP contains no matching customer
    When the customer mapping lookup executes
    Then the mapping status is NotFound
    And no ERP write is sent
    And the native profile remains unchanged

  Scenario: An existing ERP customer requires human approval
    Given a matching ERP customer
    When the customer mapping lookup executes
    Then the mapping status is RequiresReview
    And the ERP identifier is not linked automatically
    When an authorized reviewer explicitly links the candidate
    Then the mapping status is Linked

  Scenario: An outage is distinct from a missing customer
    Given a customer lookup fails with a transient HTTP error
    Then the mapping status is Failed
    And a retry is scheduled
    When the retry becomes due and ERP returns no match
    Then the mapping status is NotFound
    And no ERP write is sent

  Scenario: A lost creation response is not replayed
    Given a customer is absent in ERP
    When explicit creation is submitted and the outcome is uncertain
    Then the creation intent has already been persisted
    And the mapping requires review
    When ensure is called again
    Then a second ERP write is not submitted

  Scenario: Linked profile is only a preview
    Given a linked customer whose mobile and national code match
    When a profile preview is requested
    Then differing native values are marked Conflict
    And a guild candidate requires review
    And no local profile or mapping revision is changed
