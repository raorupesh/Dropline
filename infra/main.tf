terraform {
  required_version = ">= 1.6, < 2.0"
}

# Derive the local connection targets from Compose. No cloud provider or secrets.
locals {
  services = yamldecode(file("${path.module}/compose.yaml")).services
  bindings = { for name, service in local.services : name => split(":", one(service.ports)) }
}

output "local_endpoints" {
  value = { for name, binding in local.bindings : name => join(":", slice(binding, 0, 2)) }
  precondition {
    condition     = alltrue([for b in local.bindings : length(b) == 3 && b[0] == "127.0.0.1"])
    error_message = "Publish exactly one IPv4 loopback port per service."
  }
}
