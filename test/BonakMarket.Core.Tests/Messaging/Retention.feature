Feature: Retain durable message identity while removing terminal content

  Scenario: Redeliver an already processed message after retention
    Given a processed Inbox message older than the retention period
    When the retention task redacts its payload and headers
    And the original envelope is delivered again to the same consumer
    Then the receiver acknowledges the existing identity without inserting another Inbox row
    And a conflicting envelope with the same identity is rejected

  Scenario: Protect unfinished work and operator audit
    Given completed, cancelled, pending, dead-letter and review messages
    When retention runs
    Then only sufficiently old completed or cancelled content is redacted
    And unresolved messages remain available for investigation
    And manual operator history is preserved
