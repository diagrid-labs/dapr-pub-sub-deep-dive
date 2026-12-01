# The Dapr CLI comes from the dapr-cli devcontainer feature and
# "dapr init --runtime-version 1.19.2" runs from postCreateCommand in devcontainer.json.

# Install Diagrid CLI
curl -o- https://downloads.diagrid.io/cli/install.sh | bash
sudo mv ./diagrid /usr/local/bin

# Demo1-Declarative loads a local secret store from this git-ignored file
cp -n Demo1-Declarative/Resources/secrets.json.example Demo1-Declarative/Resources/secrets.json
