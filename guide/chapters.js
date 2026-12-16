// Each chapter names a focus target and explains the current task. No callbacks.
export const chapters = {
  login: [
    '[data-tour-id="login"]',
    'Follow a Member Payment',
    'Alice will fund a wallet, review a payment and send it to Bob. All balances are fictional.',
    'Choose Sign In as Alice to open the payer’s workspace.',
  ],
  provision: [
    '[data-tour-id="provision"]',
    'Set Up the Member Wallet',
    'A signed-in member needs a wallet ready on the selected network before funding or paying.',
    'Choose Create Wallet and check the network and readiness indicator.',
  ],
  deposit: [
    '[data-tour-id="deposit"]',
    'Open Funding',
    'A payment requires enough funds for the amount and the fee.',
    'Choose Add Funds to open the deposit form.',
  ],
  fund: [
    '[data-tour-id="fund"]',
    'Add Test Funds',
    'Use the sample deposit of 10 dUSDC to cover the transfer and fee.',
    'Review the amount and choose Request Funding. The balance changes after confirmation.',
  ],
  check: [
    '[data-tour-id="reconcile"]',
    'Reconcile the Saved Request',
    'Pending and unknown outcomes require a status check on the same request. Submitting another one could duplicate it.',
    'Choose Check Status and inspect the result in Recent Transactions.',
  ],
  review: [
    '[data-tour-id="review"]',
    'Set the Payment Terms',
    'The example sends 2.50 dUSDC and charges 0.25 dUSDC. Check that the available balance covers both.',
    'Check the recipient and amount, keep the Confirmed scenario and choose Save Exact Review.',
  ],
  authorize: [
    '[data-tour-id="authorize"]',
    'Authorize the Review',
    'Fresh authorization binds this member to the saved terms. Check the amount, recipient, fee and expiry.',
    'Choose Simulate Authorization to confirm this review.',
  ],
  sign: [
    '[data-tour-id="sign"]',
    'Sign the Exact Payment',
    'Authorization has succeeded. The payment still needs the wallet signature and a settlement check.',
    'Choose Simulate Signing once.',
  ],
  switch: [
    '[data-tour-id="switch"]',
    'Verify the Other Side',
    'The sender now has a confirmed debit. Check the recipient’s independent activity.',
    'Switch to the recipient using the header control.',
  ],
  receipt: [
    '[data-tour-id="receipt"]',
    'Read the Confirmed Receipt',
    'Check the incoming entry and compare it with the sender’s amount.',
    'Open the receipt to verify the recorded result.',
  ],
  finish: [
    '[data-tour-id="close"]',
    'Verify the Outcome',
    'Inspect the confirmed details in this synthetic receipt. No real funds moved.',
    'Finish the tour, then close the receipt when you are ready.',
  ],
};
