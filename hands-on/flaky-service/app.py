"""
Flaky Wallet Service - A deliberately unreliable microservice for Temporal training.

This service simulates a real-world API that occasionally fails.
Use it to demonstrate why Temporal's retry and compensation features matter.

Endpoints:
    POST /accounts          - Create a new account
    GET  /accounts/{id}     - Get account balance
    POST /accounts/{id}/credit   - Add money (can fail!)
    POST /accounts/{id}/debit    - Remove money (can fail!)

Configuration:
    Set FAILURE_RATE environment variable (0.0 to 1.0, default 0.3 = 30% failures)
"""

from flask import Flask, jsonify, request
import os
import random
import uuid
from datetime import datetime

app = Flask(__name__)

# In-memory "database"
accounts = {}
transactions = []

# Configurable failure rate (default 30%)
FAILURE_RATE = float(os.environ.get("FAILURE_RATE", "0.3"))

def maybe_fail(operation: str):
    """Randomly fail based on FAILURE_RATE"""
    if random.random() < FAILURE_RATE:
        app.logger.warning(f"💥 Simulated failure in {operation}!")
        return jsonify({
            "error": "Service temporarily unavailable",
            "operation": operation,
            "retry": True
        }), 503
    return None

@app.route("/health", methods=["GET"])
def health():
    """Health check - always succeeds"""
    return jsonify({"status": "healthy", "failure_rate": FAILURE_RATE})

@app.route("/accounts", methods=["POST"])
def create_account():
    """Create a new account with zero balance"""
    data = request.json or {}

    account_id = data.get("account_id") or str(uuid.uuid4())[:8]

    if account_id in accounts:
        return jsonify({"error": "Account already exists"}), 409

    accounts[account_id] = {
        "id": account_id,
        "balance": 0,
        "created_at": datetime.utcnow().isoformat(),
        "name": data.get("name", "Unnamed")
    }

    app.logger.info(f"✅ Created account {account_id}")
    return jsonify(accounts[account_id]), 201

@app.route("/accounts/<account_id>", methods=["GET"])
def get_account(account_id: str):
    """Get account details and balance"""
    if account_id not in accounts:
        return jsonify({"error": "Account not found"}), 404

    return jsonify(accounts[account_id])

@app.route("/accounts/<account_id>/credit", methods=["POST"])
def credit_account(account_id: str):
    """Add money to account - THIS CAN FAIL!"""

    # Maybe fail randomly
    failure = maybe_fail("credit")
    if failure:
        return failure

    if account_id not in accounts:
        return jsonify({"error": "Account not found"}), 404

    data = request.json or {}
    amount = data.get("amount", 0)

    if amount <= 0:
        return jsonify({"error": "Amount must be positive"}), 400

    # Record transaction
    tx_id = str(uuid.uuid4())[:8]
    old_balance = accounts[account_id]["balance"]
    accounts[account_id]["balance"] += amount
    new_balance = accounts[account_id]["balance"]

    transaction = {
        "id": tx_id,
        "account_id": account_id,
        "type": "credit",
        "amount": amount,
        "old_balance": old_balance,
        "new_balance": new_balance,
        "timestamp": datetime.utcnow().isoformat()
    }
    transactions.append(transaction)

    app.logger.info(f"✅ Credit {account_id}: +${amount} (${old_balance} → ${new_balance})")
    return jsonify(transaction), 200

@app.route("/accounts/<account_id>/debit", methods=["POST"])
def debit_account(account_id: str):
    """Remove money from account - THIS CAN FAIL!"""

    # Maybe fail randomly
    failure = maybe_fail("debit")
    if failure:
        return failure

    if account_id not in accounts:
        return jsonify({"error": "Account not found"}), 404

    data = request.json or {}
    amount = data.get("amount", 0)

    if amount <= 0:
        return jsonify({"error": "Amount must be positive"}), 400

    if accounts[account_id]["balance"] < amount:
        return jsonify({
            "error": "Insufficient funds",
            "balance": accounts[account_id]["balance"],
            "requested": amount
        }), 400

    # Record transaction
    tx_id = str(uuid.uuid4())[:8]
    old_balance = accounts[account_id]["balance"]
    accounts[account_id]["balance"] -= amount
    new_balance = accounts[account_id]["balance"]

    transaction = {
        "id": tx_id,
        "account_id": account_id,
        "type": "debit",
        "amount": amount,
        "old_balance": old_balance,
        "new_balance": new_balance,
        "timestamp": datetime.utcnow().isoformat()
    }
    transactions.append(transaction)

    app.logger.info(f"✅ Debit {account_id}: -${amount} (${old_balance} → ${new_balance})")
    return jsonify(transaction), 200

@app.route("/accounts/<account_id>/transactions", methods=["GET"])
def get_transactions(account_id: str):
    """Get transaction history for an account"""
    if account_id not in accounts:
        return jsonify({"error": "Account not found"}), 404

    account_txs = [t for t in transactions if t["account_id"] == account_id]
    return jsonify(account_txs)

@app.route("/reset", methods=["POST"])
def reset():
    """Reset all data - useful for testing"""
    accounts.clear()
    transactions.clear()
    app.logger.info("🔄 Database reset")
    return jsonify({"status": "reset complete"})

if __name__ == "__main__":
    print(f"""
╔══════════════════════════════════════════════════════════════╗
║           🎰 FLAKY WALLET SERVICE 🎰                         ║
║                                                              ║
║  Failure Rate: {FAILURE_RATE*100:>5.1f}%                                       ║
║  Set FAILURE_RATE env var to change (0.0 - 1.0)              ║
║                                                              ║
║  Endpoints:                                                  ║
║    POST /accounts              - Create account              ║
║    GET  /accounts/{{id}}         - Get balance                ║
║    POST /accounts/{{id}}/credit  - Add money (can fail!)      ║
║    POST /accounts/{{id}}/debit   - Remove money (can fail!)   ║
║    POST /reset                 - Clear all data              ║
╚══════════════════════════════════════════════════════════════╝
""")
    app.run(host="0.0.0.0", port=5050, debug=True)
