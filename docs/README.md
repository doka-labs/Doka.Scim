# Documentation

These documents explain how to host the Doka.Scim provider in an application,
how to connect provisioning sources to local accounts and services, which
behavior the provider guarantees, and why the design looks the way it does.
The [README](../README.md) in the repository root covers installation and a
first integration.

## Tutorials

| Document | Purpose |
| --- | --- |
| [Set up a first SCIM endpoint](tutorials/first-endpoint.md) | Builds a host with a database, authentication and one channel, sends a first request and connects Entra and Okta. |
| [Customer JSON and a later CSV with extra fields](guides/customer-imports.md) | Walks through a JSON file as the main source of a customer and a CSV file that patches extra fields. |
| [Feed users and groups from CSV or JSON files](guides/file-channel.md) | Runs the records of a file as SCIM operations of a configured channel, with keys, removal rule and safeguards. |
| [REST channel for customer records](guides/rest-channel.md) | Serves users and groups in the customer format with merge patch, problem details, conditional requests and idempotent POST. |

## How-to guides

| Document | Purpose |
| --- | --- |
| [Link users of separate tenants to an application account](guides/account-links.md) | Links the Users of separate tenants to one local account, hands an account over to a new User, and covers field ownership, local overrides and access grants. |
| [Access and security audit](guides/access-audit.md) | Registers an audit consumer that observes each request to a SCIM endpoint. |
| [Administrative recovery](guides/administrative-recovery.md) | Resumes a detached account link or an approved mapping generation through the recovery service. |
| [Custom attribute uniqueness](guides/custom-attribute-uniqueness.md) | Declares server or global uniqueness for custom attributes and handles their conflicts. |
| [Device deletion and application network access](guides/device-deletion.md) | Decides what happens to network access when a SCIM Device is deleted. |
| [EndpointApp credentials at control and telemetry services](guides/endpoint-services.md) | Authenticates EndpointApp connections at the services that consume the provisioned credentials. |
| [Entra connection activation](guides/entra-profile.md) | Activates the Entra compatibility rules for a connection and its inventory. |
| [Duplicate JSON members in SCIM requests](guides/json-duplicate-agreements.md) | Qualifies a known client that sends duplicate JSON members. |
| [Temporal limits on SCIM searches](guides/search-rate.md) | Configures the search budgets per tenant, source and client. |
| [Publish Security Event Tokens](guides/set-push.md) | Publishes resource changes as Security Event Tokens to a receiving feed. |
| [Register an authenticated subject through /Me](guides/subject-registration.md) | Authorizes a principal to create and manage its own subject through `/Me`. |
| [Test the application against an isolated host](guides/testing.md) | Runs application integration tests against an isolated loopback host. |
| [Configure a database adapter](guides/database-adapters.md) | Configures MariaDB, MySQL, PostgreSQL, SQLite or SQL Server, the membership graph, the generated migration and compiled models. |
| [Apply SCIM operations without the HTTP provider](guides/without-http-provider.md) | Calls the EF store or the protocol package directly with the checks the HTTP provider would perform. |

## Reference

| Document | Purpose |
| --- | --- |
| [Configuration](reference/configuration.md) | Lists every option type, the service capabilities, the channel configuration and the sample configuration keys with defaults, ranges and checks. |
| [Extension points](reference/extension-points.md) | Lists every public `IScim*` interface by feature, who implements it and the behavior without it. |
| [Feature matrix](reference/features.md) | Shows what is on by default, how each capability is switched on or off and what it needs. |
| [Doka.AspNetCore.Scim](hosting.md) | Describes the HTTP provider: discovery, limits, admission, Bulk, search, validators and hosting checks. |
| [Resource change history](journal.md) | Describes the change journal, its audit access and the confirmation of conditional writes. |
| [RFC conformance](conformance/README.md) | Lists every statement of the implemented SCIM, SET delivery and REST channel standards with its proof review and the tests referenced for it. |

## Explanation

| Document | Purpose |
| --- | --- |
| [Architecture](architecture.md) | Shows the packages, the channels and the division of work between host and provider, the path of a write request, the store unit, the background workers and the data model. |
| [Search and pagination](architecture/search-and-pagination.md) | Shows how a search is admitted, read and paged, and how cursors are built and checked. |
| [Bulk and asynchronous requests](architecture/bulk-and-async.md) | Shows how Bulk operations are ordered and admitted, and how asynchronous requests are accepted, executed and answered. |
| [Events and deliveries](architecture/events-and-deliveries.md) | Shows how Security Event Tokens and target deliveries are staged with a write and delivered, retried, blocked and recovered. |
| [Accounts, imports and file channels](architecture/accounts-and-file-channels.md) | Shows how source Users become local accounts, and how a file channel writes resources. |
| [Device and EndpointApp services](architecture/device-services.md) | Shows how EndpointApp connections are admitted, how FDO vouchers are transferred and what a Device deletion triggers. |
| [Architecture decisions](decisions/README.md) | Records the design decisions of the repository with their alternatives and consequences. |
