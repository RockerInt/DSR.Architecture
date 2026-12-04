; Unshipped analyzer release — staged for v1.0.0.
; DSR0003 was removed with the V1 Result types (docs/Refactors/Application/FinalFixedLog.md),
; so it is no longer listed (RS2002: a listed rule must have a descriptor).

### New Rules

Rule ID     | Category                    | Severity | Notes
------------|-----------------------------|----------|-------------------------------------------------------------------
DSR0005     | DsrArchitecture.Enforcement | Error    | IEventPublisher used inside a use-case pipeline behavior: IUseCaseBehavior or MediatR IPipelineBehavior.
DSR0007     | DsrArchitecture.Enforcement | Error    | IDomainEventDispatcher implementation reaches a broker/IO type.
DSR_DOM_001 | DsrArchitecture.Enforcement | Warning  | New DomainException throws are forbidden in Domain code.
DSR_RES_001 | DsrArchitecture.Enforcement | Error    | ErrorCode namespace 'dsr.*' is reserved for the framework.
DSR_RES_002 | DsrArchitecture.Enforcement | Error    | Error must be constructed with a catalog ErrorCode, not a raw string.
