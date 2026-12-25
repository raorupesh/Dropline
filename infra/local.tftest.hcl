run "local_dependencies" {
  command = plan
  assert {
    condition     = output.local_endpoints == { postgres = "127.0.0.1:55432", redis = "127.0.0.1:56379" }
    error_message = "The local endpoints changed. Check the documented developer ports."
  }
  assert {
    condition     = alltrue([for service in local.services : !try(service.privileged, false) && !can(service.volumes) && can(service.healthcheck) && can(service.tmpfs)])
    error_message = "Local dependencies must be disposable, unprivileged and health checked."
  }
}
